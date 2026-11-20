using Grimoire.Server.Features.Catalog.Internal.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The unchanged-source and seed no-op rules as a pure function over the latest completed
/// import (design Decisions 7, 8, and 10). The database half calls it before the
/// <c>started</c> audit and again under the write lock.
/// </summary>
public sealed class CatalogImportDecisionRuleTests
{
    private static readonly DateTimeOffset Updated = new(2026, 6, 1, 21, 36, 1, TimeSpan.Zero);

    private static readonly CatalogImportProvenance Snapshot = new(
        CatalogImportConstants.SnapshotSourceKind,
        CatalogImportConstants.FullCatalogSelection,
        "https://data.scryfall.io/default-cards/default-cards-1.json",
        Updated,
        500_000_000,
        "https://api.scryfall.com/sets",
        Updated,
        "digest");

    private static readonly CatalogImportProvenance Seed = new(
        CatalogImportConstants.SeedSourceKind,
        CatalogImportConstants.FullCatalogSelection,
        "https://data.scryfall.io/default-cards/default-cards-0.json",
        Updated,
        53_360_490,
        "https://api.scryfall.com/sets",
        Updated,
        "seed-digest");

    private static readonly CatalogSourceRequest SnapshotRequest = new(CatalogImportConstants.SnapshotSourceKind, Force: false);
    private static readonly CatalogSourceRequest SeedRequest = new(CatalogImportConstants.SeedSourceKind, Force: false);

    [Fact]
    public void AnUnchangedLiveSourceIsSkipped()
    {
        Assert.Equal(
            CatalogImportDecision.SkipUnchangedSource,
            Decide(SnapshotRequest, Snapshot, latestAny: Seed, latestSnapshot: Snapshot));
    }

    [Fact]
    public void TheSourceTimestampComparesAtSecondPrecision()
    {
        var candidate = Snapshot with { SourceUpdatedAt = Updated.AddMilliseconds(654) };

        Assert.Equal(CatalogImportDecision.SkipUnchangedSource, Decide(SnapshotRequest, candidate, null, Snapshot));
        Assert.Equal(
            CatalogImportDecision.Import,
            Decide(SnapshotRequest, candidate with { SourceUpdatedAt = Updated.AddSeconds(1) }, null, Snapshot));
    }

    [Fact]
    public void AMissingSourceTimestampNeverMatches()
    {
        Assert.Equal(
            CatalogImportDecision.Import,
            Decide(SnapshotRequest, Snapshot, null, Snapshot with { SourceUpdatedAt = null }));
        Assert.Equal(
            CatalogImportDecision.Import,
            Decide(SnapshotRequest, Snapshot with { SourceUpdatedAt = null }, null, Snapshot with { SourceUpdatedAt = null }));
    }

    [Theory]
    [InlineData("download")]
    [InlineData("size")]
    [InlineData("sets-uri")]
    [InlineData("sets-digest")]
    [InlineData("selection")]
    public void AnyComparedProvenanceDifferenceImports(string field)
    {
        var latest = field switch
        {
            "download" => Snapshot with { DownloadUri = "https://data.scryfall.io/other.json" },
            "size" => Snapshot with { Size = 1 },
            "sets-uri" => Snapshot with { SetsSourceUri = "file:///imports/sets.json" },
            "sets-digest" => Snapshot with { SetsDigest = "other" },
            _ => Snapshot with { Selection = "commander_legal" }
        };

        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest, Snapshot, null, latest));
    }

    [Fact]
    public void TheSetUpdateTimeIsNotCompared()
    {
        Assert.Equal(
            CatalogImportDecision.SkipUnchangedSource,
            Decide(SnapshotRequest, Snapshot with { SetsUpdatedAt = null }, null, Snapshot));
    }

    [Fact]
    public void ForceOrAFileOverrideAlwaysImportsASnapshot()
    {
        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest with { Force = true }, Snapshot, null, Snapshot));
        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest with { FromFile = "/imports/cards.json" }, Snapshot, null, Snapshot));
        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest with { SetsFromFile = "/imports/sets.json" }, Snapshot, null, Snapshot));
        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest, Snapshot, Snapshot, latestSnapshot: null));
    }

    [Fact]
    public void BootstrapFindsACompletedFullSnapshotWithoutComparingProvenance()
    {
        var unrelated = Snapshot with { DownloadUri = "x", SourceUpdatedAt = null };

        Assert.Equal(CatalogImportDecision.SeedNoOp, Decide(SeedRequest, Seed, latestAny: unrelated, latestSnapshot: unrelated));
        Assert.Equal(
            CatalogImportDecision.Import,
            Decide(SeedRequest, Seed, latestAny: unrelated with { Selection = "other" }, latestSnapshot: null));
    }

    [Fact]
    public void BootstrapIsANoOpOnlyWhenTheLatestSeedMatchesTheBundle()
    {
        Assert.Equal(CatalogImportDecision.SeedNoOp, Decide(SeedRequest, Seed, Seed, null));
        Assert.Equal(CatalogImportDecision.Import, Decide(SeedRequest, Seed, Seed with { SetsDigest = "older" }, null));
        // A seed compares its own selection with the bundle's.
        Assert.Equal(CatalogImportDecision.Import, Decide(SeedRequest, Seed with { Selection = null }, Seed, null));
        Assert.Equal(CatalogImportDecision.SeedNoOp, Decide(SeedRequest, Seed with { Selection = null }, Seed with { Selection = null }, null));
        Assert.Equal(CatalogImportDecision.Import, Decide(SeedRequest, Seed, latestAny: null, latestSnapshot: null));
    }

    [Fact]
    public void ForcedBootstrapReimportsOverAMatchingSeed()
    {
        Assert.Equal(CatalogImportDecision.Import, Decide(SeedRequest with { Force = true }, Seed, Seed, null));
        Assert.Equal(CatalogImportDecision.Import, Decide(SeedRequest with { Force = true }, Seed, Snapshot, Snapshot));
    }

    [Fact]
    public void ASnapshotRequestIgnoresALatestSeed()
    {
        Assert.Equal(CatalogImportDecision.Import, Decide(SnapshotRequest, Seed, latestAny: Seed, latestSnapshot: null));
    }

    private static CatalogImportDecision Decide(
        CatalogSourceRequest request,
        CatalogImportProvenance candidate,
        CatalogImportProvenance? latestAny,
        CatalogImportProvenance? latestSnapshot)
    {
        return CatalogImportDecisionRule.Decide(new CatalogImportDecisionInput(request, candidate, latestAny, latestSnapshot));
    }
}
