using System.Globalization;
using System.Net;
using System.Text;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Decks.Validation;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Catalog.Support;

/// <summary>
/// The support manifest loader over synthetic files in a temporary directory: each
/// availability with its one event, a single read however many callers wait, no read before
/// <see cref="ICatalogSupportManifest.EnsureLoadedAsync"/> or after it, and the one end-to-end
/// startup test that reads the committed seed manifest.
/// </summary>
public sealed class CatalogSupportManifestLoaderTests : IDisposable
{
    private static readonly string WalkManifestPath = PostgreSqlFixture.FixturePath("playtest", "walks", CatalogSupportManifestLoader.FileName);

    private readonly ScratchDirectory _scratch = new();
    private readonly TestLogCollectorProvider _logs = new();
    private readonly ILoggerFactory _loggerFactory;

    public CatalogSupportManifestLoaderTests()
    {
        _loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(_logs));
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AnAvailableManifestLoadsWithOneLoadedEvent()
    {
        var loader = Loader(WalkLines());

        await loader.EnsureLoadedAsync(Cancellation);

        Assert.Equal(CatalogSupportManifestAvailability.Available, loader.Availability);
        Assert.True(loader.Manifest.IsAvailable);
        Assert.Equal(TestSupportManifests.WalkFixtureManifest.Rows.Keys, loader.Manifest.Rows.Keys);
        var loaded = Assert.Single(SupportEvents());
        Assert.Equal(1500, loaded.EventId.Id);
        Assert.Contains(
            "outcome=loaded fileName=rules_support_manifest.jsonl format=rules-support-manifest-v2 parserVersion=oracle-parser-2 cardCount=48 rowCount=48",
            loaded.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingManifestIsUnavailableWithOneEvent()
    {
        var loader = new CatalogSupportManifestLoader(new CatalogSeedBundle(_scratch.Root), Logger());

        await loader.EnsureLoadedAsync(Cancellation);

        AssertUnavailable(loader, CatalogSupportManifestAvailability.ManifestMissing, "reason=manifest_missing parserVersion=none grammarDigest=none");
    }

    [Theory]
    [InlineData("header", "reason=manifest_malformed parserVersion=none grammarDigest=none")]
    [InlineData("row", "reason=manifest_malformed parserVersion=oracle-parser-2")]
    [InlineData("count", "reason=manifest_malformed parserVersion=oracle-parser-2")]
    public async Task AMalformedManifestIsUnavailableWithOneEvent(string defect, string expected)
    {
        var lines = WalkLines();
        string[] malformed = defect switch
        {
            "header" => ["not json", .. lines[1..]],
            "row" => [.. lines[..^1], "{\"oracleId\":"],
            _ => lines[..^1]
        };
        var loader = Loader(malformed);

        await loader.EnsureLoadedAsync(Cancellation);

        AssertUnavailable(loader, CatalogSupportManifestAvailability.ManifestMalformed, expected);
    }

    [Theory]
    [InlineData("parserVersion", "oracle-parser-1", "parserVersion=oracle-parser-1")]
    [InlineData("grammarDigest", "0000000000000000000000000000000000000000000000000000000000000000", "parserVersion=oracle-parser-2 grammarDigest=0000000000000000000000000000000000000000000000000000000000000000")]
    public async Task AVersionMismatchedManifestIsUnavailableWithOneEvent(string field, string other, string expected)
    {
        // The current values come from the library, so a grammar change needs no edit here.
        var current = field == "parserVersion" ? OracleCompilation.ParserVersion : OracleCompilation.GrammarDigest;
        var lines = WalkLines();
        Assert.Contains($"\"{field}\":\"{current}\"", lines[0], StringComparison.Ordinal);
        var loader = Loader([lines[0].Replace($"\"{field}\":\"{current}\"", $"\"{field}\":\"{other}\"", StringComparison.Ordinal), .. lines[1..]]);

        await loader.EnsureLoadedAsync(Cancellation);

        AssertUnavailable(loader, CatalogSupportManifestAvailability.ManifestVersionMismatch, "reason=manifest_version_mismatch " + expected);
    }

    /// <summary>
    /// Every card is unsupported with <c>support_manifest_unavailable</c> against an
    /// unavailable manifest, whichever reason made it so.
    /// </summary>
    [Fact]
    public async Task EveryCardIsUnsupportedAgainstAnUnavailableManifest()
    {
        var loader = new CatalogSupportManifestLoader(new CatalogSeedBundle(_scratch.Root), Logger());
        await loader.EnsureLoadedAsync(Cancellation);
        var support = new CardCapabilitySupport(loader);

        var decisions = support.Decide([.. PlaytestGameFixtures.Cards.Select(PlaytestGameFixtures.Facts)]);

        Assert.All(decisions, static decision =>
        {
            Assert.Equal(SupportAssessmentState.Unavailable, decision.Assessment.State);
            Assert.Equal(CapabilityUnsupportedReasons.SupportManifestUnavailable, decision.UnsupportedReason);
        });
    }

    [Fact]
    public async Task ConcurrentCallersShareOneReadAndOneEvent()
    {
        var loader = Loader(WalkLines());

        await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => loader.EnsureLoadedAsync(Cancellation), Cancellation)));
        await loader.EnsureLoadedAsync(Cancellation);

        Assert.Equal(1, loader.ReadCount);
        Assert.Single(SupportEvents());
        Assert.Equal(CatalogSupportManifestAvailability.Available, loader.Availability);
    }

    [Fact]
    public void TheManifestThrowsRatherThanReadsBeforeTheLoad()
    {
        var loader = Loader(WalkLines());
        var validator = new DeckCommanderValidator(new FakeTimeProvider(CommanderDeckDraft.At), new CardCapabilitySupport(loader));
        var draft = new CommanderDeckDraft().Commander(TestCards.Kefnet).Entry(TestCards.Island, 99);

        Assert.Throws<InvalidOperationException>(() => loader.Manifest);
        Assert.Throws<InvalidOperationException>(() => loader.Availability);
        Assert.Throws<InvalidOperationException>(() => validator.Validate(draft.Construction(), draft.Facts, null, commanderReady: true));
        Assert.Equal(0, loader.ReadCount);
        Assert.Empty(SupportEvents());
    }

    /// <summary>
    /// The validator's explicit-input form reads nothing at call time: the loaded manifest is
    /// process-lifetime data, so a validation leaves the loader's read count where it was.
    /// </summary>
    [Fact]
    public async Task AnExplicitFormValidationLeavesTheReadCountUnchanged()
    {
        var loader = Loader(WalkLines());
        await loader.EnsureLoadedAsync(Cancellation);
        var validator = new DeckCommanderValidator(new FakeTimeProvider(CommanderDeckDraft.At), new CardCapabilitySupport(loader));
        var draft = new CommanderDeckDraft().Commander(TestCards.Kefnet).Entry(TestCards.Island, 99);
        Assert.Equal(1, loader.ReadCount);

        var report = validator.Validate(draft.Construction(), draft.Facts, null, commanderReady: true);

        Assert.Matches("^capabilities-[0-9a-f]{64}$", report.Facts.CapabilityBundleVersion);
        Assert.Equal(1, loader.ReadCount);
        Assert.Single(SupportEvents());
    }

    /// <summary>
    /// The one end-to-end startup test that reads the committed seed manifest: the web host's
    /// warm-up loads it before the host serves a request, writes one loaded event, and leaves
    /// it available. Its parse time is the event's elapsed time.
    /// </summary>
    [Fact]
    public async Task TheWebHostLoadsTheCommittedSeedManifestBeforeItServes()
    {
        await using var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
            builder.ConfigureLogging(logging => logging.AddProvider(_logs)));
        factory.ReadsSeedSupportManifest = true;
        using var client = factory.CreateClient();

        var manifest = factory.Services.GetRequiredService<ICatalogSupportManifest>();
        var loaded = Assert.Single(SupportEvents());
        using var response = await client.GetAsync("/health/live", Cancellation);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.IsType<CatalogSupportManifestLoader>(manifest);
        Assert.Equal(CatalogSupportManifestAvailability.Available, manifest.Availability);
        Assert.Equal(1500, loaded.EventId.Id);
        Assert.Equal(manifest.Manifest.Rows.Count, Convert.ToInt64(loaded.Properties["cardCount"], CultureInfo.InvariantCulture));
        Assert.Single(SupportEvents());
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"Committed support manifest: {manifest.Manifest.Rows.Count} cards parsed in {loaded.Properties["elapsedMs"]} ms.");
    }

    public void Dispose()
    {
        _loggerFactory.Dispose();
        _logs.Dispose();
        _scratch.Dispose();
    }

    private static string[] WalkLines() => File.ReadAllLines(WalkManifestPath);

    private CatalogSupportManifestLoader Loader(IEnumerable<string> lines)
    {
        _scratch.Write(CatalogSupportManifestLoader.FileName, Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
        return new CatalogSupportManifestLoader(new CatalogSeedBundle(_scratch.Root), Logger());
    }

    private ILogger<CatalogSupportManifestLoader> Logger() => _loggerFactory.CreateLogger<CatalogSupportManifestLoader>();

    private List<CapturedLogEntry> SupportEvents() =>
        [.. _logs.Entries.Where(static entry => entry.EventId.Id is >= 1500 and <= 1509)];

    private void AssertUnavailable(CatalogSupportManifestLoader loader, CatalogSupportManifestAvailability availability, string expected)
    {
        Assert.Equal(availability, loader.Availability);
        Assert.Same(SupportManifest.Unavailable, loader.Manifest);
        Assert.Equal(1, loader.ReadCount);
        var unavailable = Assert.Single(SupportEvents());
        Assert.Equal(1501, unavailable.EventId.Id);
        Assert.Equal(LogLevel.Warning, unavailable.Level);
        Assert.Contains(expected, unavailable.Message, StringComparison.Ordinal);
        var decision = Assert.Single(new CardCapabilitySupport(loader).Decide([PlaytestGameFixtures.Facts(PlaytestGameFixtures.Card("arcane-signet"))]));
        Assert.Equal(CapabilityUnsupportedReasons.SupportManifestUnavailable, decision.UnsupportedReason);
    }
}
