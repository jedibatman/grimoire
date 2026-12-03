using System.Text.Json;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Catalog.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.PlaytestSupport;

/// <summary>
/// The mechanic support contract (add-mechanic-glossary design Decision 7) without a database:
/// capability presence from the embedded taxonomy, keyword coverage over a scripted rules support
/// snapshot, and the states in which keyword coverage and keyword cards read nothing.
/// </summary>
public sealed class CatalogMechanicSupportTests : IDisposable
{
    private static readonly Guid BothKeywordsId = Guid.Parse("e1000000-0000-4000-8000-000000000001");
    private static readonly Guid VigilanceOnlyId = Guid.Parse("e1000000-0000-4000-8000-000000000002");
    private static readonly Guid NotCommanderId = Guid.Parse("e1000000-0000-4000-8000-000000000003");
    private static readonly Guid FlyerId = Guid.Parse("e1000000-0000-4000-8000-000000000004");
    private static readonly Guid UnseededId = Guid.Parse("e1000000-0000-4000-8000-000000000005");

    /// <summary>Compiles Complete, so its row is <c>covered</c>; it holds two keywords, one in lowercase.</summary>
    private static readonly DeckCatalogCardFacts BothKeywords = Creature(BothKeywordsId, "Twin Wader", "Flying, vigilance", ["Flying", "vigilance"], "commander");

    /// <summary>Text the parser cannot read, so its row is <c>not_supported</c>.</summary>
    private static readonly DeckCatalogCardFacts VigilanceOnly = RulesSupportCards.Card(
        VigilanceOnlyId, "Watch Relic", "Artifact", "{1}", "Whenever the moon is full, ponder the void.", "commander") with
    { Keywords = ["VIGILANCE"] };

    /// <summary>Covered, but legal in Modern only, so Commander coverage never counts it.</summary>
    private static readonly DeckCatalogCardFacts NotCommander = Creature(NotCommanderId, "Modern Wader", "Flying", ["Flying"], "modern");

    private static readonly DeckCatalogCardFacts Flyer = Creature(FlyerId, "Sky Wader", "Flying", ["Flying"], "commander");

    /// <summary>Commander-legal with no manifest row: <c>not_in_seed</c>, never covered.</summary>
    private static readonly DeckCatalogCardFacts Unseeded = Creature(UnseededId, "Unseeded Wader", "Vigilance", ["Vigilance"], "commander");

    private static readonly DeckCatalogCardFacts[] AllCards = [BothKeywords, VigilanceOnly, NotCommander, Flyer, Unseeded];

    private readonly ApplicationLifetime _lifetime = new(NullLogger<ApplicationLifetime>.Instance);
    private readonly RecordingReadinessInvalidation _invalidations = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
    private readonly List<RulesSupportSnapshots> _snapshots = [];

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var snapshots in _snapshots)
        {
            snapshots.Dispose();
        }
    }

    [Fact]
    public void CapabilityPresenceIsEveryTaxonomyCapabilityInFileOrder()
    {
        using var file = File.OpenRead(Path.Combine(IngestionTestSupport.RepositoryRoot(), "scripts", "rules-coverage", "data", "capability-taxonomy.json"));
        using var document = JsonDocument.Parse(file);
        var expected = document.RootElement.GetProperty("capabilities").EnumerateArray()
            .Select(static capability => (
                Id: capability.GetProperty("id").GetString()!,
                Present: capability.GetProperty("present").GetBoolean(),
                Rules: string.Join(' ', capability.GetProperty("rules").EnumerateArray().Select(static rule => rule.GetString()))))
            .ToList();

        var presence = Support(new SnapshotSource(AllCards)).CapabilityPresence();

        Assert.Equal(128, presence.Count);
        Assert.Equal(expected, presence.Select(static capability => (capability.Id, capability.Present, string.Join(' ', capability.Rules))));
        Assert.Contains(presence, static capability => capability.Present);
        Assert.Contains(presence, static capability => !capability.Present);
        Assert.Equal(CapabilityTaxonomy.Embedded.Capabilities.Count, presence.Count);
    }

    [Fact]
    public void TheTaxonomyKeepsItsExistingMembersAndAddsPresenceAndOrder()
    {
        var taxonomy = CapabilityTaxonomy.Embedded;

        Assert.Equal(taxonomy.Ordered.Select(static capability => capability.Id).Order(StringComparer.Ordinal), taxonomy.Capabilities.Keys.Order(StringComparer.Ordinal));
        Assert.All(taxonomy.Ordered, capability => Assert.Same(capability, taxonomy.Find(capability.Id)));
        Assert.Equal("Trample", taxonomy.Find("cap.trample")!.Name);
    }

    [Theory]
    [InlineData("""{"schema":"capability-taxonomy-v1","capabilities":[{"id":"cap.a","name":"A","kind":"mechanic","rules":[]}]}""")]
    [InlineData("""{"schema":"capability-taxonomy-v1","capabilities":[{"id":"cap.a","name":"A","kind":"mechanic","rules":[],"present":"yes"}]}""")]
    [InlineData("""{"schema":"capability-taxonomy-v1","capabilities":[{"id":"cap.a","name":"A","kind":"mechanic","rules":[],"present":null}]}""")]
    public void ATaxonomyCapabilityWithoutABooleanPresentFlagIsRejected(string json)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

        var error = Assert.Throws<InvalidDataException>(() => CapabilityTaxonomy.Parse(stream));
        Assert.Equal("A capability has no present flag.", error.Message);
    }

    /// <summary>
    /// With both flags present, a repeated id is still refused for the repetition, so the present
    /// check does not hide the duplicate-id guard.
    /// </summary>
    [Fact]
    public void ATaxonomyListingAnIdTwiceIsRejectedWhenBothCapabilitiesHaveAPresentFlag()
    {
        using var stream = new MemoryStream("""{"schema":"capability-taxonomy-v1","capabilities":[{"id":"cap.a","name":"A","kind":"k","rules":[],"present":true},{"id":"cap.a","name":"B","kind":"k","rules":[],"present":false}]}"""u8.ToArray());

        var error = Assert.Throws<InvalidDataException>(() => CapabilityTaxonomy.Parse(stream));
        Assert.Equal("The capability taxonomy lists cap.a twice.", error.Message);
    }

    /// <summary>
    /// A set counts as a union under keyword equality: a card holding two names of one set, in
    /// different letter case, counts once in the total and once among the covered.
    /// </summary>
    [Fact]
    public async Task KeywordCoverageCountsEachCommanderCardOncePerSet()
    {
        var source = new SnapshotSource(AllCards);
        var support = Support(source);

        var result = await support.KeywordCoverageAsync(
            [["Flying", "Vigilance"], ["flying"], ["Wind Walk"], ["  vigilance ", "VIGILANCE"], []],
            Cancellation);

        var sets = Assert.IsType<CatalogKeywordCoverageResult.Available>(result).Sets;
        Assert.Equal(
            new CatalogKeywordCoverage[] { new(2, 4), new(2, 2), new(0, 0), new(1, 3), new(0, 0) },
            sets);
        Assert.Equal(1, source.Reads);
    }

    /// <summary>
    /// With no snapshot for the current import, keyword coverage awaits the one shared build the
    /// format routes await; a cancelled request stops waiting while the build runs on.
    /// </summary>
    [Fact]
    public async Task KeywordCoverageAwaitsTheSharedBuildAndACancelledWaitLeavesItRunning()
    {
        var source = new SnapshotSource(AllCards) { Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        var snapshots = Snapshots(source);
        var support = new CatalogMechanicSupport(new FakeCatalogReadiness(CatalogState.Available), snapshots, UnreadCatalog());

        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var abandoned = support.KeywordCoverageAsync([["Flying"]], cancelled.Token);
        var coverage = support.KeywordCoverageAsync([["Flying"]], Cancellation);
        var format = snapshots.GetAsync(Cancellation);
        await source.WaitForReadsAsync(1);
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        Assert.False(coverage.IsCompleted);
        Assert.False(format.IsCompleted);
        source.Gate.SetResult();

        Assert.Equal(new CatalogKeywordCoverage[] { new(2, 2) }, Assert.IsType<CatalogKeywordCoverageResult.Available>(await coverage).Sets);
        Assert.IsType<RulesSupportRead.Ready>(await format);
        Assert.IsType<CatalogKeywordCoverageResult.Available>(await support.KeywordCoverageAsync([["Flying"]], Cancellation));
        Assert.Equal(1, source.Reads);
    }

    [Theory]
    [InlineData(CatalogSupportManifestAvailability.ManifestMissing, "manifest_missing")]
    [InlineData(CatalogSupportManifestAvailability.ManifestMalformed, "manifest_malformed")]
    [InlineData(CatalogSupportManifestAvailability.ManifestVersionMismatch, "manifest_version_mismatch")]
    public async Task AnUnavailableSupportManifestAnswersUnavailableWithoutReading(CatalogSupportManifestAvailability availability, string reason)
    {
        var source = new SnapshotSource(AllCards);
        var support = Support(source, new InMemoryCatalogSupportManifest(Manifest(), availability));

        var result = await support.KeywordCoverageAsync([["Flying"]], Cancellation);

        Assert.Equal(reason, Assert.IsType<CatalogKeywordCoverageResult.Unavailable>(result).Reason);
        Assert.Equal(0, source.Observations);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task ARememberedBuildFailureAnswersUnavailableUntilItsBackoffEnds()
    {
        var source = new SnapshotSource(AllCards) { Failure = new InvalidOperationException("scripted") };
        var support = Support(source);

        var first = await support.KeywordCoverageAsync([["Flying"]], Cancellation);
        var second = await support.KeywordCoverageAsync([["Flying"]], Cancellation);

        Assert.Equal(RulesSupportUnavailableReasons.SnapshotFailed, Assert.IsType<CatalogKeywordCoverageResult.Unavailable>(first).Reason);
        Assert.Equal(RulesSupportUnavailableReasons.SnapshotFailed, Assert.IsType<CatalogKeywordCoverageResult.Unavailable>(second).Reason);
        Assert.Equal(1, source.Reads);

        // Once the backoff ends, the next request builds again and is answered.
        source.Failure = null;
        _clock.Advance(RulesSupportSnapshots.InitialBackoff);
        var recovered = await support.KeywordCoverageAsync([["Flying"]], Cancellation);

        Assert.IsType<CatalogKeywordCoverageResult.Available>(recovered);
        Assert.Equal(2, source.Reads);
    }

    [Fact]
    public async Task APermissionFailureEndingTheReadAnswersUnavailable()
    {
        var source = new SnapshotSource(AllCards) { Failure = new PostgresException("permission denied for table catalog_oracle_cards", "ERROR", "ERROR", "42501") };
        var support = Support(source);

        var result = await support.KeywordCoverageAsync([["Flying"]], Cancellation);

        Assert.Equal(CatalogReadFailures.PrivilegeDeniedReason, Assert.IsType<CatalogKeywordCoverageResult.Unavailable>(result).Reason);
        Assert.Equal(1, _invalidations.Calls);
    }

    [Theory]
    [InlineData(CatalogState.Absent, "catalog_absent")]
    [InlineData(CatalogState.Incompatible, "catalog_shape_version_mismatch")]
    [InlineData(CatalogState.NotReady, "catalog_not_ready")]
    public async Task ACatalogThatIsNotAvailableIsAnsweredWithoutReading(CatalogState state, string reason)
    {
        var source = new SnapshotSource(AllCards);
        var catalog = new CountingContextFactory();
        var support = new CatalogMechanicSupport(new FakeCatalogReadiness(state, reason), Snapshots(source), Catalog(catalog));

        var coverage = await support.KeywordCoverageAsync([["Flying"]], Cancellation);
        var cards = await support.KeywordCardsAsync(["Flying"], 12, Cancellation);

        Assert.Equal(reason, Assert.IsType<CatalogKeywordCoverageResult.Unavailable>(coverage).Reason);
        Assert.Equal(state, Assert.IsType<CatalogKeywordCardsResult.Unavailable>(cards).State);
        Assert.Equal(0, source.Observations);
        Assert.Equal(0, source.Reads);
        Assert.Equal(0, catalog.Created);
    }

    [Fact]
    public async Task KeywordCardsWithNoKeywordLeftAfterTrimmingReadsNothing()
    {
        var catalog = new CountingContextFactory();
        var support = new CatalogMechanicSupport(new FakeCatalogReadiness(CatalogState.Available), Snapshots(new SnapshotSource(AllCards)), Catalog(catalog));

        var cards = await support.KeywordCardsAsync([" ", ""], 12, Cancellation);

        var available = Assert.IsType<CatalogKeywordCardsResult.Available>(cards);
        Assert.Equal(0, available.Total);
        Assert.Empty(available.Cards);
        Assert.Equal(0, catalog.Created);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(25)]
    public async Task KeywordCardsRefusesALimitOutsideOneToTwentyFour(int limit)
    {
        var support = new CatalogMechanicSupport(new FakeCatalogReadiness(CatalogState.Available), Snapshots(new SnapshotSource(AllCards)), UnreadCatalog());

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => support.KeywordCardsAsync(["Flying"], limit, Cancellation));
        Assert.Equal(24, ICatalogMechanicSupport.MaximumKeywordCards);
    }

    [Fact]
    public void ThePlaytestSupportRegistrationAddsTheContract()
    {
        var services = new ServiceCollection().AddCatalogPlaytestSupport();

        var descriptor = Assert.Single(services, static service => service.ServiceType == typeof(ICatalogMechanicSupport));
        Assert.Equal(typeof(CatalogMechanicSupport), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);
    }

    private static DeckCatalogCardFacts Creature(Guid id, string name, string oracleText, string[] keywords, params string[] legalFormats) =>
        RulesSupportCards.Card(id, name, "Creature — Spirit", "{1}{B}", oracleText, legalFormats) with
        {
            Keywords = [.. keywords],
            Power = "2",
            Toughness = "2",
        };

    private static SupportManifest Manifest() => SupportManifest.FromRows(
    [
        TestSupportManifests.RowOf(RulesSupportFacts.From(BothKeywords)),
        SupportManifestRows.FromCompilation(RulesSupportFacts.From(VigilanceOnly), TestSupportManifests.NotSupported),
        TestSupportManifests.RowOf(RulesSupportFacts.From(NotCommander)),
        TestSupportManifests.RowOf(RulesSupportFacts.From(Flyer)),
    ]);

    private CatalogMechanicSupport Support(SnapshotSource source, ICatalogSupportManifest? manifest = null) =>
        new(new FakeCatalogReadiness(CatalogState.Available), Snapshots(source, manifest), UnreadCatalog());

    private RulesSupportSnapshots Snapshots(SnapshotSource source, ICatalogSupportManifest? manifest = null)
    {
        var snapshots = new RulesSupportSnapshots(
            manifest ?? new InMemoryCatalogSupportManifest(Manifest()),
            source,
            _invalidations,
            _clock,
            _lifetime,
            NullLogger<RulesSupportSnapshots>.Instance);
        _snapshots.Add(snapshots);
        return snapshots;
    }

    private static CatalogReadService UnreadCatalog() => Catalog(new CountingContextFactory());

    private static CatalogReadService Catalog(CountingContextFactory contexts) =>
        new(contexts, new RecordingReadinessInvalidation(), new ManualTimeProvider(DateTimeOffset.UnixEpoch), new CatalogKeywordSpellings());

    /// <summary>A catalog context factory that counts and refuses every context: these tests read no catalog table.</summary>
    private sealed class CountingContextFactory : IDbContextFactory<CatalogDbContext>
    {
        private int _created;

        public int Created => Volatile.Read(ref _created);

        public CatalogDbContext CreateDbContext()
        {
            Interlocked.Increment(ref _created);
            throw new InvalidOperationException("This test reads no catalog table.");
        }
    }

    /// <summary>A facts stream over fixed cards at one import that may wait at a gate or fail instead.</summary>
    private sealed class SnapshotSource(IEnumerable<DeckCatalogCardFacts> cards) : IRulesSupportCardSource
    {
        private readonly DeckCatalogCardFacts[] _cards = [.. cards];
        private int _observations;
        private int _reads;

        public TaskCompletionSource? Gate { get; init; }

        public Exception? Failure { get; set; }

        public int Observations => Volatile.Read(ref _observations);

        public int Reads => Volatile.Read(ref _reads);

        public Task<RulesSupportObservation> ObserveAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _observations);
            return Task.FromResult<RulesSupportObservation>(new RulesSupportObservation.Observed(CatalogState.Available, FixedRulesSupportCardSource.Import));
        }

        public async Task<RulesSupportCardsRead> ReadAsync(IRulesSupportCardSink sink, CancellationToken cancellationToken)
        {
            sink.Begin(FixedRulesSupportCardSource.Import, null);
            Interlocked.Increment(ref _reads);
            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            if (Failure is { } failure)
            {
                throw failure;
            }

            foreach (var card in _cards)
            {
                sink.Add(card);
            }

            return new RulesSupportCardsRead.Completed(_cards.Length);
        }

        public async Task WaitForReadsAsync(int reads)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (Reads < reads)
            {
                await Task.Delay(5, timeout.Token);
            }
        }
    }
}
