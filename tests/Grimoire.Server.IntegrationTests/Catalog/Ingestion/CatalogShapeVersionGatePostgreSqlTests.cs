using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Grimoire.Server.Features.Catalog.Internal.Signals;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// "Refuse catalog access on a shape version mismatch": with the <c>catalog</c> shape row
/// missing (<c>absent</c>) or naming another manifest version (<c>incompatible</c>), no
/// catalog write reaches the six tables. Seed and snapshot imports refuse before any audit;
/// pricing and signal evaluation refuse with event 1563 without writing their own rows.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogShapeVersionGatePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string OracleA = "b1000000-0000-4000-8000-000000000001";
    private const string PrintA1 = "c1000000-0000-4000-8000-000000000001";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public static TheoryData<string?, string> Versions() => new()
    {
        { null, CatalogObservationProbe.ShapeAbsentReason },
        { "v2", CatalogObservationProbe.ShapeIncompatibleReason }
    };

    [Theory]
    [MemberData(nameof(Versions))]
    public async Task SeedAndSnapshotImportsAreRefusedWithoutChangingTheSixTables(string? version, string reason)
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        var sets = Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray(Set("ldg")) }.ToJsonString());
        var cards = JsonArray([Card(PrintA1, OracleA, "Alpha")]);
        database.WriteSeedBundle(cards, sets);
        database.StubLiveSnapshot(cards, sets);
        var file = database.WriteImportFile("cards.json", cards);
        await fixture.SetCatalogShapeVersionAsMigratorAsync(version, Cancellation);
        var before = await fixture.CaptureCatalogRowDigestAsync(Cancellation);

        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => database.SeedAsync(Cancellation));
        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => database.SnapshotAsync(Cancellation));
        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => database.SnapshotAsync(Cancellation, fromFile: file));

        Assert.Equal(before, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
        var refusals = database.Logs.Entries.Where(static entry => entry.EventId.Id == 1563).ToList();
        Assert.Equal(3, refusals.Count);
        Assert.All(refusals, entry => Assert.Equal(reason, entry.Properties["reason"] as string));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("v2")]
    public async Task APricingRefreshRefusesWithoutWritingTheSixTables(string? version)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await fixture.SetCatalogShapeVersionAsMigratorAsync(version, Cancellation);
        var before = await fixture.CaptureCatalogRowDigestAsync(Cancellation);

        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation));

        Assert.Equal(before, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
        Assert.Equal(0, host.Scryfall.BulkFetches);
        var refusal = Assert.Single(host.Events(1563));
        Assert.Equal(CatalogPricingRefresher.PricingRoute, refusal.Properties["route"] as string);
        Assert.Equal(version is null ? CatalogObservationProbe.ShapeAbsentReason : CatalogObservationProbe.ShapeIncompatibleReason, refusal.Properties["reason"] as string);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("v2")]
    public async Task ASignalEvaluationRefusesWithoutWritingTheSixTables(string? version)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await fixture.SetCatalogShapeVersionAsMigratorAsync(version, Cancellation);
        var before = await fixture.CaptureCatalogRowDigestAsync(Cancellation);

        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => host.Get<CatalogSignalRunner>().RunAsync(null, null, Cancellation));

        Assert.Equal(before, await fixture.CaptureCatalogRowDigestAsync(Cancellation));
        Assert.Equal(0, host.Scryfall.BulkFetches);
        var refusal = Assert.Single(host.Events(1563));
        Assert.Equal(CatalogSignalRunner.SignalRoute, refusal.Properties["route"] as string);
        Assert.Equal(version is null ? CatalogObservationProbe.ShapeAbsentReason : CatalogObservationProbe.ShapeIncompatibleReason, refusal.Properties["reason"] as string);
    }
}
