using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using Grimoire.GameRules.Glossary;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Playtesting.Internal.Glossary;

/// <summary>The list operation's validated filters: a trimmed query (null or blank for none), a kind, and an engine status.</summary>
internal sealed record GlossaryListQuery(string? Query, MechanicKind? Kind, MechanicEngineStatus? EngineStatus);

/// <summary>A detail read: the mechanic, or the rules state of the edition that has no such identifier.</summary>
internal abstract record GlossaryDetailRead
{
    private GlossaryDetailRead()
    {
    }

    public sealed record Found(GlossaryDetailResponse Response) : GlossaryDetailRead;

    public sealed record NotFound(GlossaryRulesState RulesState) : GlossaryDetailRead;
}

/// <summary>
/// The mechanic glossary's read model (add-mechanic-glossary design Decision 8):
/// <list type="number">
/// <item>The <c>rules</c> and <c>rules_text</c> shapes are probed. When either is not available
/// the rules state is <c>unavailable</c> and no ruleset table is read.</item>
/// <item>In one read-only <c>REPEATABLE READ</c> transaction, the latest completed ruleset is read
/// with readiness's ordering (<see cref="PlaytestRulesetReader.LatestCompletedFirst"/>), with one <c>EXISTS</c> for its
/// text rows; then, unless <see cref="GlossaryModelCache"/> holds that ruleset's model, its 701 and
/// 702 text rows joined to their entries for the order position.</item>
/// <item>The rules library builds the rule-dependent model with the capability presence the
/// published <see cref="ICatalogMechanicSupport"/> contract gives, and the cache keeps it for that
/// ruleset identifier. Entries and text rows are never updated, and a ruleset's text rows are all
/// added in one transaction, so a ruleset with text never changes.</item>
/// <item>Per request, keyword coverage comes from one contract call, and a detail read also asks
/// for its first 12 example cards. Neither ever refuses the request: an unavailable answer is
/// reported in the body.</item>
/// </list>
/// Identifiers are matched against the model only; no request value reaches SQL. It logs nothing,
/// and never prints rule text.
/// </summary>
internal sealed class GlossaryReadService(
    IPlaytestingAvailabilityProbe probe,
    IDbContextFactory<PlaytestingDbContext> contexts,
    ICatalogMechanicSupport support,
    GlossaryModelCache cache)
{
    /// <summary>The example cards a detail read asks for.</summary>
    public const int ExampleCardLimit = 12;

    private const string KeywordActionsPrefix = "701.";
    private const string KeywordAbilitiesPrefix = "702.";

    public async Task<GlossaryListResponse> ListAsync(GlossaryListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var model = await ReadModelAsync(cancellationToken);
        var matches = MechanicGlossary.Search(model, query.Query, query.Kind, query.EngineStatus);
        var (coverageState, coverage) = await CoverageAsync(model.Mechanics, cancellationToken);

        List<GlossaryMechanicSummary> data =
        [
            .. matches.Select(match => GlossaryRepresentations.Summary(
                match.Mechanic,
                coverage.GetValueOrDefault(match.Mechanic.Id),
                match.Match)),
        ];
        return new GlossaryListResponse(
            data,
            new GlossaryListMeta(data.Count, GlossaryRepresentations.Rules(model.RulesState, model.Ruleset), new GlossaryCoverageMeta(coverageState)));
    }

    public async Task<GlossaryDetailRead> GetAsync(string id, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(id);
        var model = await ReadModelAsync(cancellationToken);
        if (model.Find(id) is not { } mechanic)
        {
            return new GlossaryDetailRead.NotFound(model.RulesState);
        }

        // Coverage and the example cards are independent catalog reads, each on its own context,
        // so the first detail after a start waits for the longer of the two builds, not both
        // (speed-up-mechanic-glossary design Decision 3). WhenAll observes both failures.
        var coverageRead = CoverageAsync([mechanic], cancellationToken);
        var examplesRead = support.KeywordCardsAsync([.. mechanic.CatalogKeywords], ExampleCardLimit, cancellationToken);
        await Task.WhenAll(coverageRead, examplesRead);
        var (coverageState, coverage) = await coverageRead;
        var examples = await examplesRead;
        return new GlossaryDetailRead.Found(new GlossaryDetailResponse(
            GlossaryRepresentations.Detail(mechanic, coverage.GetValueOrDefault(mechanic.Id), GlossaryRepresentations.Examples(examples)),
            new GlossaryDetailMeta(GlossaryRepresentations.Rules(model.RulesState, model.Ruleset), new GlossaryCoverageMeta(coverageState))));
    }

    /// <summary>The rule-dependent model of the latest completed ruleset, or an empty one that names its state.</summary>
    internal async Task<MechanicGlossaryModel> ReadModelAsync(CancellationToken cancellationToken)
    {
        var availability = await probe.ProbeAsync(cancellationToken);
        if (!availability.RulesTextAvailable)
        {
            return MechanicGlossary.Empty(GlossaryRulesState.Unavailable, null);
        }

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        await context.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY", cancellationToken);

        var latest = await PlaytestRulesetReader.LatestCompletedFirst(context.Rulesets.AsNoTracking())
            .Select(ruleset => new LatestRuleset(
                new GlossaryRulesetKey(ruleset.IngestedAt, ruleset.InsertedAt, ruleset.Id),
                ruleset.RulesVersion,
                ruleset.EffectiveDate,
                ruleset.SourceKind,
                ruleset.SourceUri,
                ruleset.SourceSha256,
                ruleset.ParserVersion,
                ruleset.Status,
                ruleset.RuleCount,
                ruleset.HeadingCount,
                context.RuleTexts.Any(text => text.RulesetId == ruleset.Id)))
            .FirstOrDefaultAsync(cancellationToken);

        if (latest is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return MechanicGlossary.Empty(GlossaryRulesState.NoRuleset, null);
        }

        var manifest = latest.Manifest();
        if (!latest.HasText)
        {
            await transaction.CommitAsync(cancellationToken);
            return MechanicGlossary.Empty(GlossaryRulesState.NoText, manifest);
        }

        if (cache.Find(latest.Key.Id) is { } cached)
        {
            await transaction.CommitAsync(cancellationToken);
            return cached;
        }

        var rulesetId = latest.Key.Id;
        var rows = await context.RuleTexts
            .AsNoTracking()
            .Where(text => text.RulesetId == rulesetId &&
                           (text.Number.StartsWith(KeywordActionsPrefix) || text.Number.StartsWith(KeywordAbilitiesPrefix)))
            .Join(
                context.RuleEntries.AsNoTracking().Where(entry => entry.RulesetId == rulesetId),
                static text => text.Number,
                static entry => entry.Number,
                static (text, entry) => new { text.Number, entry.OrderIndex, text.Body, text.Examples })
            .ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var edition = new GlossaryEdition(
            manifest,
            [.. rows.Select(static row => new GlossaryEditionRule(row.Number, row.OrderIndex, row.Body, Examples(row.Examples)))]);
        var model = MechanicGlossary.Build(edition, Capabilities());
        cache.Store(latest.Key, model);
        return model;
    }

    /// <summary>
    /// Keyword coverage of <paramref name="mechanics"/>, by mechanic identifier, from one contract
    /// call. With no mechanic nothing is counted, so nothing is read and the state is unavailable.
    /// </summary>
    private async Task<(GlossaryCoverageStateToken State, IReadOnlyDictionary<string, GlossaryCoverage> ById)> CoverageAsync(
        IReadOnlyList<Mechanic> mechanics,
        CancellationToken cancellationToken)
    {
        var none = new Dictionary<string, GlossaryCoverage>(StringComparer.Ordinal);
        if (mechanics.Count == 0)
        {
            return (GlossaryCoverageStateToken.Unavailable, none);
        }

        var result = await support.KeywordCoverageAsync(
            [.. mechanics.Select(static mechanic => (IReadOnlyCollection<string>)mechanic.CatalogKeywords)],
            cancellationToken);
        if (result is not CatalogKeywordCoverageResult.Available available)
        {
            return (GlossaryCoverageStateToken.Unavailable, none);
        }

        if (available.Sets.Count != mechanics.Count)
        {
            throw new InvalidOperationException("The mechanic support contract answered a different number of keyword sets.");
        }

        var byId = new Dictionary<string, GlossaryCoverage>(StringComparer.Ordinal);
        for (var index = 0; index < mechanics.Count; index++)
        {
            byId[mechanics[index].Id] = GlossaryRepresentations.Coverage(available.Sets[index]);
        }

        return (GlossaryCoverageStateToken.Available, byId);
    }

    /// <summary>The embedded taxonomy's capabilities, in taxonomy order, with presence and rule anchors.</summary>
    private ImmutableArray<GlossaryCapability> Capabilities() =>
    [
        .. support.CapabilityPresence().Select(static capability =>
            new GlossaryCapability(capability.Id, capability.Present, [.. capability.Rules])),
    ];

    /// <summary>A text row's examples: the stored JSON array of strings, in source order.</summary>
    private static ImmutableArray<string> Examples(string json) =>
        [.. JsonSerializer.Deserialize<string[]>(json) ?? throw new InvalidDataException("A rule text row's examples are not an array.")];

    /// <summary>The latest completed ruleset's row and whether it has text rows.</summary>
    private sealed record LatestRuleset(
        GlossaryRulesetKey Key,
        string RulesVersion,
        DateOnly? EffectiveDate,
        string SourceKind,
        string SourceUri,
        string SourceSha256,
        string ParserVersion,
        string Status,
        int RuleCount,
        int HeadingCount,
        bool HasText)
    {
        public RulesetManifest Manifest() => new()
        {
            RulesVersion = RulesVersion,
            EffectiveDate = EffectiveDate,
            SourceKind = SourceKind,
            SourceUri = SourceUri,
            SourceSha256 = SourceSha256,
            ParserVersion = ParserVersion,
            Status = Status,
            RuleCount = RuleCount,
            HeadingCount = HeadingCount,
        };
    }
}

/// <summary>
/// A ruleset's place in <see cref="PlaytestRulesetReader.LatestCompletedFirst"/>'s ordering: a
/// later key is a later ruleset. <see cref="Guid.CompareTo(Guid)"/> orders identifiers as
/// PostgreSQL orders <c>uuid</c> values.
/// </summary>
internal readonly record struct GlossaryRulesetKey(DateTime IngestedAt, DateTime InsertedAt, Guid Id)
    : IComparable<GlossaryRulesetKey>
{
    public int CompareTo(GlossaryRulesetKey other)
    {
        var ingested = IngestedAt.CompareTo(other.IngestedAt);
        if (ingested != 0)
        {
            return ingested;
        }

        var inserted = InsertedAt.CompareTo(other.InsertedAt);
        return inserted != 0 ? inserted : Id.CompareTo(other.Id);
    }
}

/// <summary>
/// The one cached glossary model: the rule-dependent part of the latest ruleset with text, keyed by
/// that ruleset's identifier. Only a model of the same or a later ruleset replaces it, so a slow
/// request that read an older ruleset never overwrites a newer model. Capability presence is part
/// of the model; it comes from the taxonomy compiled into the server, so it never changes within a
/// process.
/// </summary>
internal sealed class GlossaryModelCache
{
    private readonly Lock _gate = new();
    private Entry? _entry;

    /// <summary>The model built for <paramref name="rulesetId"/>, or null.</summary>
    public MechanicGlossaryModel? Find(Guid rulesetId) =>
        Volatile.Read(ref _entry) is { } entry && entry.Key.Id == rulesetId ? entry.Model : null;

    /// <summary>Keeps <paramref name="model"/> unless the cache holds a later ruleset's model.</summary>
    public void Store(GlossaryRulesetKey key, MechanicGlossaryModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        lock (_gate)
        {
            if (_entry is null || _entry.Key.CompareTo(key) <= 0)
            {
                Volatile.Write(ref _entry, new Entry(key, model));
            }
        }
    }

    private sealed record Entry(GlossaryRulesetKey Key, MechanicGlossaryModel Model);
}
