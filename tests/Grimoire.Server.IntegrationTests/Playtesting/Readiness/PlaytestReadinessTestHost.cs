using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// The readiness tests' own PostgreSQL container: they add a clean Commander banlist snapshot,
/// a completed ruleset, and a synthetic commander, and toggle catalog and rules states, so no
/// other suite may share the database.
/// </summary>
[CollectionDefinition(Name)]
public sealed class PlaytestReadinessPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "playtesting-readiness-postgresql";
}

/// <summary>
/// Readiness and freshness over the real Decks and Catalog contracts and the real ruleset
/// reader, on the deck services host's migrated database with the catalog fixture, the deck
/// supplement, and the banlist fixture. Each contract is wrapped in a counting decorator, so a
/// test can count loads or answer one contract as unavailable. Once per database it adds a
/// newer clean Commander banlist snapshot (one resolved ban, of Sol Ring), a completed
/// ruleset, and a printless legendary "Grizzly Bears", which the real support contract grants,
/// so a table of its decks can be ready.
/// </summary>
internal sealed class PlaytestReadinessTestHost : IAsyncDisposable
{
    /// <summary>
    /// The synthetic commander: a printless legendary vanilla "Grizzly Bears", blue identity,
    /// granted <c>covered</c> by the real support contract.
    /// </summary>
    public static readonly Guid Bears = Guid.Parse("e1000000-0000-4000-8000-000000000001");

    /// <summary>The clean Commander banlist snapshot, the latest completed one.</summary>
    public static readonly Guid CleanSnapshot = Guid.Parse("e2000000-0000-4000-8000-000000000001");

    /// <summary>The completed ruleset.</summary>
    public static readonly Guid Ruleset = Guid.Parse("e3000000-0000-4000-8000-000000000001");

    public const string RulesVersion = "readiness-rules-v1";

    public const string Seed = "readiness-seed";

    private static readonly ConditionalWeakTable<PostgreSqlFixture, object> Prepared = new();
    private static readonly SemaphoreSlim PrepareGate = new(1, 1);

    private PlaytestReadinessTestHost(DeckServicesTestHost decks)
    {
        Decks = decks;
        var services = decks.Services;
        Reader = new CountingConstructionReader(services.GetRequiredService<IDeckConstructionReader>());
        Banlists = new CountingBanlistReader(services.GetRequiredService<IDeckCommanderBanlistReader>());
        Cards = new CountingCatalogCards(services.GetRequiredService<ICatalogDeckCards>());
        CatalogReadiness = new CountingCatalogReadiness(services.GetRequiredService<ICatalogReadiness>());
        Rulesets = new CountingRulesetReader(services.GetRequiredService<IPlaytestRulesetReader>());
        Validation = new RecordingValidation(services.GetRequiredService<IDeckCommanderValidation>());
        Adapter = services.GetRequiredService<IPlaytestAdapter>();
        Readiness = new PlaytestReadiness(
            Reader,
            Banlists,
            Cards,
            CatalogReadiness,
            Rulesets,
            services.GetRequiredService<IPlaytestingAvailabilityProbe>(),
            new PlaytestReadinessEvaluator(Adapter, Validation));
        Freshness = new PlaytestDeckFreshness(Reader, Adapter);
    }

    public static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public DeckServicesTestHost Decks { get; }

    public PostgreSqlFixture Fixture => Decks.Fixture;

    public CountingConstructionReader Reader { get; }

    public CountingBanlistReader Banlists { get; }

    public CountingCatalogCards Cards { get; }

    public CountingCatalogReadiness CatalogReadiness { get; }

    public CountingRulesetReader Rulesets { get; }

    public RecordingValidation Validation { get; }

    public IPlaytestAdapter Adapter { get; }

    public PlaytestReadiness Readiness { get; }

    public PlaytestDeckFreshness Freshness { get; }

    /// <summary>
    /// The deck services' support manifest: a row for every catalog card in the database, each
    /// <c>covered</c> when it compiles Complete.
    /// </summary>
    public InMemoryCatalogSupportManifest SupportManifest =>
        Assert.IsType<InMemoryCatalogSupportManifest>(Decks.Services.GetRequiredService<ICatalogSupportManifest>());

    /// <summary>The host over <paramref name="fixture"/>, with every contract the real one.</summary>
    public static async Task<PlaytestReadinessTestHost> CreateAsync(PostgreSqlFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        var decks = await DeckServicesTestHost.CreateAsync(fixture);
        try
        {
            await PrepareAsync(fixture, Cancellation);
            await TestSupportManifests.CoverCatalogAsync(decks.Services, fixture, Cancellation);
            return new PlaytestReadinessTestHost(decks);
        }
        catch
        {
            await decks.DisposeAsync();
            throw;
        }
    }

    public Task<Guid> NewUserAsync() => Decks.NewUserAsync();

    /// <summary>
    /// A valid Commander deck of the synthetic commander and 99 Islands.
    /// </summary>
    public Task<Guid> ReadyDeckAsync(Guid ownerId, string name) => DeckAsync(ownerId, name, Bears, (DeckCards.Island, 99));

    /// <summary>A Commander deck with <paramref name="commander"/> and the given mainboard entries.</summary>
    public async Task<Guid> DeckAsync(Guid ownerId, string name, Guid? commander, params (Guid Card, int Quantity)[] mainboard)
    {
        ArgumentNullException.ThrowIfNull(mainboard);
        var deckId = await Decks.CreateDeckAsync(ownerId, name);
        if (commander is { } commanderId)
        {
            await Decks.DesignateAsync(ownerId, deckId, commanderId);
        }

        foreach (var (card, quantity) in mainboard)
        {
            await Decks.PutEntryAsync(ownerId, deckId, "mainboard", card, quantity);
        }

        return deckId;
    }

    /// <summary>A ready human deck and three ready opponents, in request order.</summary>
    public async Task<(Guid Human, ImmutableArray<Guid> Opponents)> ReadyTableAsync(Guid ownerId)
    {
        var human = await ReadyDeckAsync(ownerId, "Human Ready");
        ImmutableArray<Guid> opponents =
        [
            await ReadyDeckAsync(ownerId, "Opponent Ready A"),
            await ReadyDeckAsync(ownerId, "Opponent Ready B"),
            await ReadyDeckAsync(ownerId, "Opponent Ready C"),
        ];
        return (human, opponents);
    }

    public static PlaytestTableRequest Request(Guid human, params IEnumerable<Guid> opponents) =>
        new(human, [.. opponents.Select(static id => id.ToString("D"))]);

    public Task<PlaytestPreparation> PrepareAsync(Guid ownerId, Guid human, params IEnumerable<Guid> opponents) =>
        Readiness.PrepareAsync(ownerId, Request(human, opponents), Seed, Cancellation);

    /// <summary>A preparation that must succeed.</summary>
    public async Task<PlaytestPreparation.Prepared> PreparedAsync(Guid ownerId, Guid human, params IEnumerable<Guid> opponents) =>
        Assert.IsType<PlaytestPreparation.Prepared>(await PrepareAsync(ownerId, human, opponents));

    /// <summary>Zeroes every load count.</summary>
    public void ResetCounts()
    {
        Reader.Reset();
        Banlists.Reset();
        Cards.Reset();
        CatalogReadiness.Reset();
        Rulesets.Reset();
        Validation.Reset();
    }

    /// <summary>Rewrites the <c>rules</c> shape row; null deletes it. Tests restore <see cref="RulesShape.ManifestVersion"/>.</summary>
    public Task SetRulesShapeAsync(string? version) =>
        Playtesting.Persistence.PlaytestingPersistenceTestSupport.SetShapeRowAsync(Fixture, RulesShape.ShapeName, version, Cancellation);

    public ValueTask DisposeAsync() => Decks.DisposeAsync();

    private static async Task PrepareAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken)
    {
        await PrepareGate.WaitAsync(cancellationToken);
        try
        {
            if (Prepared.TryGetValue(fixture, out _))
            {
                return;
            }

            await fixture.ExecuteMigratorAsync(
                $$"""
                INSERT INTO public.catalog_oracle_cards (id, game, provider, name, search_text, payload, inserted_at, updated_at)
                VALUES ('{{Bears}}', 'mtg', 'scryfall', 'Grizzly Bears', 'grizzly bears',
                        jsonb_build_object(
                            'layout', 'normal', 'name', 'Grizzly Bears', 'type_line', 'Legendary Creature — Bear',
                            'mana_cost', '{1}{U}', 'cmc', 2.0, 'oracle_text', '', 'power', '2', 'toughness', '2',
                            'keywords', '[]'::jsonb, 'color_identity', '["U"]'::jsonb,
                            'legalities', jsonb_build_object('commander', 'legal')),
                        TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00');
                INSERT INTO public.mtg_banlist_snapshots (
                    id, format, source_kind, source_uri, source_version, source_sha256, effective_date, status,
                    entry_count, unresolved_entry_count, error_summary, ingested_at, inserted_at, updated_at)
                VALUES ('{{CleanSnapshot}}', 'commander', 'manual', 'manual', 'readiness-clean', repeat('a', 64), '2026-11-01',
                        'completed', 1, 0, NULL, '2026-11-02 10:00:00', '2026-11-02 10:00:00', '2026-11-02 10:00:00');
                INSERT INTO public.mtg_banlist_entries (
                    id, banlist_snapshot_id, format, source_name, normalized_name, restriction_kind, condition_text, category,
                    oracle_card_id, resolution_status, resolution_notes, inserted_at, updated_at)
                VALUES ('e2100000-0000-4000-8000-000000000001', '{{CleanSnapshot}}', 'commander', 'Sol Ring', 'sol ring',
                        'banned', NULL, NULL, '{{DeckCards.SolRing}}', 'resolved', NULL,
                        '2026-11-02 10:00:00', '2026-11-02 10:00:00');
                INSERT INTO public.mtg_rulesets (
                    id, rules_version, effective_date, source_kind, source_uri, source_sha256, parser_version, status,
                    rule_count, heading_count, error_summary, ingested_at, inserted_at, updated_at)
                VALUES ('{{Ruleset}}', '{{RulesVersion}}', '2026-11-14', 'file', 'readiness-rules.txt', repeat('b', 64),
                        'structural-v1', 'completed', 5, 2, NULL, '2026-11-20 10:00:00', '2026-11-20 10:00:00',
                        '2026-11-20 10:00:00');
                """,
                cancellationToken);
            Prepared.Add(fixture, new object());
        }
        finally
        {
            PrepareGate.Release();
        }
    }
}

/// <summary>Counts construction reads and lists; answers unavailable while <see cref="Unavailable"/> is set.</summary>
internal sealed class CountingConstructionReader(IDeckConstructionReader inner) : IDeckConstructionReader
{
    private readonly List<Guid> _reads = [];
    private int _lists;

    public DecksState? Unavailable { get; set; }

    public IReadOnlyList<Guid> Reads
    {
        get
        {
            lock (_reads)
            {
                return [.. _reads];
            }
        }
    }

    public int Lists => Volatile.Read(ref _lists);

    public void Reset()
    {
        lock (_reads)
        {
            _reads.Clear();
        }

        Interlocked.Exchange(ref _lists, 0);
    }

    public Task<DecksResult<DeckConstruction?>> ReadAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        lock (_reads)
        {
            _reads.Add(deckId);
        }

        return Unavailable is { } state
            ? Task.FromResult<DecksResult<DeckConstruction?>>(new DecksResult<DeckConstruction?>.Unavailable(state))
            : inner.ReadAsync(ownerId, deckId, cancellationToken);
    }

    public Task<DecksResult<IReadOnlyList<DeckSummary>>> ListCommanderDecksAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _lists);
        return Unavailable is { } state
            ? Task.FromResult<DecksResult<IReadOnlyList<DeckSummary>>>(new DecksResult<IReadOnlyList<DeckSummary>>.Unavailable(state))
            : inner.ListCommanderDecksAsync(ownerId, cancellationToken);
    }
}

/// <summary>
/// Counts banlist reads; answers unavailable while <see cref="Unavailable"/> is set, else
/// <see cref="Override"/> while it is set.
/// </summary>
internal sealed class CountingBanlistReader(IDeckCommanderBanlistReader inner) : IDeckCommanderBanlistReader
{
    private int _reads;

    public DecksState? Unavailable { get; set; }

    public DecksResult<DeckCommanderBanlistSnapshot?>? Override { get; set; }

    public int Reads => Volatile.Read(ref _reads);

    public void Reset() => Interlocked.Exchange(ref _reads, 0);

    public Task<DecksResult<DeckCommanderBanlistSnapshot?>> ReadLatestAsync(string format, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        if (Unavailable is { } state)
        {
            return Task.FromResult<DecksResult<DeckCommanderBanlistSnapshot?>>(new DecksResult<DeckCommanderBanlistSnapshot?>.Unavailable(state));
        }

        return Override is { } read ? Task.FromResult(read) : inner.ReadLatestAsync(format, cancellationToken);
    }
}

/// <summary>Counts card-facts reads and keeps the last request; answers unavailable while <see cref="Unavailable"/> is set.</summary>
internal sealed class CountingCatalogCards(ICatalogDeckCards inner) : ICatalogDeckCards
{
    private int _reads;

    public CatalogState? Unavailable { get; set; }

    public int Reads => Volatile.Read(ref _reads);

    public IReadOnlyCollection<Guid> LastOracleCardIds { get; private set; } = [];

    public void Reset() => Interlocked.Exchange(ref _reads, 0);

    public Task<DeckCatalogCardsResult> GetAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        LastOracleCardIds = [.. oracleCardIds];
        return Unavailable is { } state
            ? Task.FromResult<DeckCatalogCardsResult>(new DeckCatalogCardsResult.Unavailable(state))
            : inner.GetAsync(oracleCardIds, printIds, cancellationToken);
    }
}

/// <summary>Counts readiness reads; answers <see cref="Override"/> while it is set.</summary>
internal sealed class CountingCatalogReadiness(ICatalogReadiness inner) : ICatalogReadiness
{
    private int _reads;

    public CatalogReadinessSnapshot? Override { get; set; }

    public int Reads => Volatile.Read(ref _reads);

    public void Reset() => Interlocked.Exchange(ref _reads, 0);

    public ValueTask<CatalogReadinessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Override is { } snapshot ? ValueTask.FromResult(snapshot) : inner.GetAsync(cancellationToken);
    }
}

/// <summary>Counts ruleset reads; answers <see cref="Override"/> while it is set.</summary>
internal sealed class CountingRulesetReader(IPlaytestRulesetReader inner) : IPlaytestRulesetReader
{
    private int _reads;

    public PlaytestRulesetRead? Override { get; set; }

    public int Reads => Volatile.Read(ref _reads);

    public void Reset() => Interlocked.Exchange(ref _reads, 0);

    public Task<PlaytestRulesetRead> ReadLatestCompletedAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Override is { } read ? Task.FromResult(read) : inner.ReadLatestCompletedAsync(cancellationToken);
    }
}

/// <summary>
/// Delegates the explicit-input form and records each call's banlist snapshot, readiness flag,
/// and returned report; the default form, which reads at call time, fails the test.
/// </summary>
internal sealed class RecordingValidation(IDeckCommanderValidation inner) : IDeckCommanderValidation
{
    private readonly List<(Guid DeckId, DeckCommanderBanlistSnapshot? Snapshot, bool CommanderReady)> _calls = [];
    private readonly List<(Guid DeckId, DeckCommanderValidationReport Report)> _reports = [];

    public IReadOnlyList<(Guid DeckId, DeckCommanderBanlistSnapshot? Snapshot, bool CommanderReady)> Calls
    {
        get
        {
            lock (_calls)
            {
                return [.. _calls];
            }
        }
    }

    /// <summary>Each call's deck and the report the validator returned, in call order.</summary>
    public IReadOnlyList<(Guid DeckId, DeckCommanderValidationReport Report)> Reports
    {
        get
        {
            lock (_calls)
            {
                return [.. _reports];
            }
        }
    }

    /// <summary>The report of the last call for <paramref name="deckId"/>.</summary>
    public DeckCommanderValidationReport LastReport(Guid deckId) =>
        Reports.Last(entry => entry.DeckId == deckId).Report;

    public void Reset()
    {
        lock (_calls)
        {
            _calls.Clear();
            _reports.Clear();
        }
    }

    public Task<DecksResult<DeckCommanderValidationReport?>> ValidateAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("Readiness validates through the explicit-input form only.");

    public DeckCommanderValidationReport Validate(
        DeckConstruction construction,
        IReadOnlyCollection<CatalogCardFacts> cardFacts,
        DeckCommanderBanlistSnapshot? banlistSnapshot,
        bool commanderReady)
    {
        ArgumentNullException.ThrowIfNull(construction);
        var report = inner.Validate(construction, cardFacts, banlistSnapshot, commanderReady);
        lock (_calls)
        {
            _calls.Add((construction.Id, banlistSnapshot, commanderReady));
            _reports.Add((construction.Id, report));
        }

        return report;
    }
}
