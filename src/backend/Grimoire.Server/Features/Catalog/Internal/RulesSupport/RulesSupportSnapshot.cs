using System.Collections.Frozen;
using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The card list statuses of a format (design Decision 6's <c>status</c>).</summary>
internal static class RulesSupportListStatuses
{
    /// <summary>Granted: covered or verified.</summary>
    public const string Covered = "covered";

    /// <summary>Granted and verified, a subset of <see cref="Covered"/>.</summary>
    public const string Verified = "verified";

    /// <summary>Current and not granted.</summary>
    public const string NotSupported = "not_supported";

    public const string Stale = "stale";

    public const string NotAssessed = "not_assessed";

    public static ImmutableArray<string> All { get; } = [Covered, Verified, NotSupported, Stale, NotAssessed];
}

/// <summary>
/// One card the snapshot read, as <see cref="IRulesSupportReads"/> exposes it: its stored
/// keywords and legal formats, its decision and what it shows, and its blocker keys. It is also
/// the entry of every format card list it belongs to.
/// </summary>
internal sealed class RulesSupportSnapshotCard
{
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    /// <summary>The stored keywords, empty when the card has none.</summary>
    public required ImmutableArray<string> Keywords { get; init; }

    /// <summary>The formats the card is <c>legal</c> or <c>restricted</c> in, in legality-list order; never empty.</summary>
    public required ImmutableArray<string> LegalFormats { get; init; }

    /// <summary>The bundle's own decision for the card.</summary>
    public required CardSupportDecision Decision { get; init; }

    /// <summary>Whether the decision grants the card: it counts as covered exactly then.</summary>
    public bool Granted => Decision.Granted;

    /// <summary>The effective tier: the row's tier when granted, otherwise <c>not_supported</c>.</summary>
    public required string Tier { get; init; }

    /// <summary>The assessment token: <c>current</c>, <c>stale</c>, or <c>not_assessed</c>.</summary>
    public required string Assessment { get; init; }

    /// <summary>Why a not-assessed card was not assessed, from its stored Commander legality; otherwise null.</summary>
    public string? NotAssessedReason { get; init; }

    /// <summary>Every blocker key (<c>kind:code</c>) in ordinal order; empty unless current and not granted.</summary>
    public required ImmutableArray<string> BlockerKeys { get; init; }

    /// <summary>The first three of <see cref="BlockerKeys"/>, described.</summary>
    public required ImmutableArray<RulesSupportBlocker> FirstBlockers { get; init; }

    /// <summary>Whether the card is in the <paramref name="status"/> list (<see cref="RulesSupportListStatuses"/>) of each of its legal formats.</summary>
    internal bool InList(string status) => status switch
    {
        RulesSupportListStatuses.Covered => Granted,
        RulesSupportListStatuses.Verified => Granted && string.Equals(Tier, RulesSupportTiers.Verified, StringComparison.Ordinal),
        RulesSupportListStatuses.NotSupported => !Granted && string.Equals(Assessment, RulesSupportAssessments.Current, StringComparison.Ordinal),
        RulesSupportListStatuses.Stale => string.Equals(Assessment, RulesSupportAssessments.Stale, StringComparison.Ordinal),
        RulesSupportListStatuses.NotAssessed => string.Equals(Assessment, RulesSupportAssessments.NotAssessed, StringComparison.Ordinal),
        _ => false,
    };

    /// <summary>The bit of each legal format's index in <see cref="LegalityProductRule.Formats"/>.</summary>
    internal int FormatMask { get; init; }
}

/// <summary>
/// One format's counts. Covered, not supported, stale, and not assessed sum to
/// <see cref="LegalCards"/>; verified is a subset of covered.
/// </summary>
internal sealed record RulesSupportFormatCounts(
    string Key,
    string Label,
    int LegalCards,
    int CoveredCards,
    int VerifiedCards,
    int NotSupportedCards,
    int StaleCards,
    int NotAssessedCards);

/// <summary>A blocker and the number of the format's current, not-granted legal cards that have it.</summary>
internal sealed record RulesSupportRankedBlocker(RulesSupportBlocker Blocker, int Cards);

/// <summary>One format of the snapshot: its counts, both ranked blocker groups in full, and its card lists.</summary>
internal sealed class RulesSupportFormat
{
    public required RulesSupportFormatCounts Counts { get; init; }

    /// <summary>Capability blockers by card count, descending, then key in ordinal order.</summary>
    public required ImmutableArray<RulesSupportRankedBlocker> CapabilityBlockers { get; init; }

    /// <summary>Every other blocker, ranked as <see cref="CapabilityBlockers"/> are.</summary>
    public required ImmutableArray<RulesSupportRankedBlocker> OtherBlockers { get; init; }

    /// <summary>Each status's cards, by invariant-lowercased name compared ordinally, then Oracle ID.</summary>
    public required FrozenDictionary<string, ImmutableArray<RulesSupportSnapshotCard>> Lists { get; init; }

    public string Key => Counts.Key;

    /// <summary>The cards of <paramref name="status"/>, or empty for an unknown status.</summary>
    public ImmutableArray<RulesSupportSnapshotCard> List(string status) =>
        Lists.TryGetValue(status, out var cards) ? cards : [];
}

/// <summary>
/// One immutable format snapshot (design Decision 5), keyed by the completed import its read
/// observed. Its formats follow <see cref="LegalityProductRule.Formats"/>.
/// </summary>
internal sealed class RulesSupportSnapshot
{
    public required RulesSupportImport? Import { get; init; }

    /// <summary>The import's source time: the catalog data date, for provenance.</summary>
    public required DateTimeOffset? CatalogDataAsOf { get; init; }

    /// <summary>The cards read: every card legal in at least one format.</summary>
    public int CardCount => Cards.Count;

    /// <summary>Every card read, by Oracle ID.</summary>
    public required FrozenDictionary<string, RulesSupportSnapshotCard> Cards { get; init; }

    public required ImmutableArray<RulesSupportFormat> Formats { get; init; }

    /// <summary>The format with the legality key <paramref name="key"/>, or null.</summary>
    public RulesSupportFormat? Format(string key)
    {
        foreach (var format in Formats)
        {
            if (string.Equals(format.Key, key, StringComparison.Ordinal))
            {
                return format;
            }
        }

        return null;
    }
}

/// <summary>
/// Builds one snapshot from one facts stream: each card's decision against the manifest, then
/// per-format counts, ranked blockers, and ordered card lists.
/// </summary>
internal sealed class RulesSupportSnapshotBuilder(SupportManifest manifest, CapabilityTaxonomy taxonomy) : IRulesSupportCardSink
{
    private const int FirstBlockerCount = 3;

    private readonly List<RulesSupportSnapshotCard> _cards = [];
    private readonly Dictionary<string, RulesSupportBlocker> _blockers = new(StringComparer.Ordinal);

    /// <summary>Whether the stream has reported the import its transaction read.</summary>
    public bool Began { get; private set; }

    /// <summary>The import the stream's transaction read, once <see cref="Began"/>.</summary>
    public RulesSupportImport? Import { get; private set; }

    public DateTimeOffset? CatalogDataAsOf { get; private set; }

    public void Begin(RulesSupportImport? import, DateTimeOffset? catalogDataAsOf)
    {
        if (Began)
        {
            throw new InvalidOperationException("A facts stream reports its import once.");
        }

        Began = true;
        Import = import;
        CatalogDataAsOf = catalogDataAsOf;
    }

    public void Add(DeckCatalogCardFacts facts) => Add(RulesSupportFacts.From(facts));

    /// <summary>One card; a card legal in no format is not kept.</summary>
    public void Add(CatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);

        var mask = 0;
        var legalFormats = ImmutableArray.CreateBuilder<string>();
        for (var index = 0; index < LegalityProductRule.Formats.Count; index++)
        {
            var key = LegalityProductRule.Formats[index].Key;
            if (facts.Legalities?.GetValueOrDefault(key) is { } status && CatalogRulesSupportCards.LegalStatuses.Contains(status, StringComparer.Ordinal))
            {
                mask |= 1 << index;
                legalFormats.Add(key);
            }
        }

        if (mask == 0)
        {
            return;
        }

        var decision = CapabilityBundle.Decide(facts, manifest);
        var assessment = decision.Assessment;
        var state = RulesSupportAssessments.ToToken(assessment.State)
            ?? throw new InvalidOperationException("A snapshot cannot be built against an unavailable support manifest.");
        var keys = RulesSupportBlockers.KeysOf(decision);
        var blockerKeys = ImmutableArray.CreateBuilder<string>(keys.Length);
        foreach (var (kind, code) in keys)
        {
            var key = RulesSupportBlockers.Key(kind, code);
            if (!_blockers.ContainsKey(key))
            {
                _blockers[key] = RulesSupportBlockers.Describe(kind, code, taxonomy);
            }

            blockerKeys.Add(key);
        }

        var allKeys = blockerKeys.MoveToImmutable();
        _cards.Add(new RulesSupportSnapshotCard
        {
            OracleCardId = facts.OracleCardId,
            Name = facts.Name,
            Keywords = facts.Keywords is { IsDefault: false } keywords ? keywords : [],
            LegalFormats = legalFormats.ToImmutable(),
            Decision = decision,
            Tier = decision.Granted ? assessment.Tier! : RulesSupportTiers.NotSupported,
            Assessment = state,
            NotAssessedReason = assessment.State == SupportAssessmentState.NotAssessed
                ? RulesSupportNotAssessedReasons.For(facts.Legalities?.GetValueOrDefault("commander"))
                : null,
            BlockerKeys = allKeys,
            FirstBlockers = [.. allKeys.Take(FirstBlockerCount).Select(key => _blockers[key])],
            FormatMask = mask,
        });
    }

    /// <summary>The snapshot of every card added.</summary>
    public RulesSupportSnapshot Build()
    {
        if (!Began)
        {
            throw new InvalidOperationException("A snapshot needs the import its stream read.");
        }

        var ordered = _cards
            .Select(static card => (Sort: card.Name.ToLowerInvariant(), Card: card))
            .OrderBy(static entry => entry.Sort, StringComparer.Ordinal)
            .ThenBy(static entry => entry.Card.OracleCardId, StringComparer.Ordinal)
            .Select(static entry => entry.Card)
            .ToArray();

        var formats = ImmutableArray.CreateBuilder<RulesSupportFormat>(LegalityProductRule.Formats.Count);
        for (var index = 0; index < LegalityProductRule.Formats.Count; index++)
        {
            var bit = 1 << index;
            formats.Add(FormatOf(LegalityProductRule.Formats[index], [.. ordered.Where(card => (card.FormatMask & bit) != 0)]));
        }

        return new RulesSupportSnapshot
        {
            Import = Import,
            CatalogDataAsOf = CatalogDataAsOf,
            Cards = _cards.ToFrozenDictionary(static card => card.OracleCardId, StringComparer.Ordinal),
            Formats = formats.MoveToImmutable(),
        };
    }

    private RulesSupportFormat FormatOf((string Key, string Label) format, RulesSupportSnapshotCard[] legal)
    {
        var lists = RulesSupportListStatuses.All.ToFrozenDictionary(
            static status => status,
            status => legal.Where(card => card.InList(status)).ToImmutableArray(),
            StringComparer.Ordinal);

        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in lists[RulesSupportListStatuses.NotSupported])
        {
            foreach (var key in card.BlockerKeys)
            {
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
        }

        var ranked = counts
            .OrderByDescending(static entry => entry.Value)
            .ThenBy(static entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => new RulesSupportRankedBlocker(_blockers[entry.Key], entry.Value))
            .ToArray();

        return new RulesSupportFormat
        {
            Counts = new RulesSupportFormatCounts(
                format.Key,
                format.Label,
                legal.Length,
                lists[RulesSupportListStatuses.Covered].Length,
                lists[RulesSupportListStatuses.Verified].Length,
                lists[RulesSupportListStatuses.NotSupported].Length,
                lists[RulesSupportListStatuses.Stale].Length,
                lists[RulesSupportListStatuses.NotAssessed].Length),
            CapabilityBlockers = [.. ranked.Where(static entry => entry.Blocker.IsCapability)],
            OtherBlockers = [.. ranked.Where(static entry => !entry.Blocker.IsCapability)],
            Lists = lists,
        };
    }
}
