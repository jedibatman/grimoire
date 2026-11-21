using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// <c>catalog-bootstrap</c> (task 4.3): the committed-seed import inline as the web role,
/// its no-op rules and <c>--force</c>, the bounded lock wait that exits <c>1</c>, and no job row.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogBootstrapPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Oracle = "b2000000-0000-4000-8000-000000000001";
    private const string Print = "c2000000-0000-4000-8000-000000000001";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static byte[] MiniCards => JsonArray([Card(Print, Oracle, "Seeded")]);

    private static byte[] MiniSets => JsonArray([Set("ldg")]);

    [Fact]
    public void ArgumentsAcceptOnlyForce()
    {
        Assert.True(CatalogBootstrapArguments.TryParse([], out var none, out _));
        Assert.False(none.Force);
        Assert.True(CatalogBootstrapArguments.TryParse(["--force"], out var forced, out _));
        Assert.True(forced.Force);
        Assert.False(CatalogBootstrapArguments.TryParse(["--from-file", "x"], out _, out var error));
        Assert.Contains("--from-file", error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnEmptyCatalogIsBootstrappedInlineWithoutAJobRowAndASecondRunIsANoOp()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(MiniCards, MiniSets);

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(
            ("seed", "completed", "full_default_cards", "https://data.scryfall.io/default-cards/default-cards-20260601213601.json",
                (DateTime?)new DateTime(2026, 6, 1, 21, 36, 1), "https://api.scryfall.com/sets", (DateTime?)new DateTime(2026, 6, 1, 23, 44, 22), (long?)null, 1, 1, 1),
            (audit.SourceKind, audit.Status, audit.Selection, audit.DownloadUri, audit.SourceUpdatedAt, audit.SetsSourceUri, audit.SetsUpdatedAt,
                audit.TargetJobId, audit.PrintCount!.Value, audit.OracleCount!.Value, audit.SetCount!.Value));
        Assert.Equal(new FileInfo(Path.Combine(database.SeedDirectory, "default_cards_seed.json.gz")).Length, audit.Size);
        Assert.Equal(0L, await database.CountAsync("grimoire_operations.jobs", Cancellation));
        Assert.Equal([Print], await database.PrintIdsAsync(Cancellation));

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1559);
    }

    [Fact]
    public async Task ACompletedSnapshotMakesBootstrapANoOpWithoutComparingProvenance()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(MiniCards, MiniSets);
        await database.InsertCompletedSnapshotAsync(Cancellation);

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(0L, await database.CountAsync("public.catalog_prints", Cancellation));

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(true), Cancellation));

        Assert.Equal(["snapshot", "seed"], (await database.AuditsAsync(Cancellation)).Select(audit => audit.SourceKind));
        Assert.Equal(1L, await database.CountAsync("public.catalog_prints", Cancellation));
    }

    [Fact]
    public async Task ASnapshotThatIsNotTheFullSelectionDoesNotStopBootstrap()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(MiniCards, MiniSets);
        await database.InsertCompletedSnapshotAsync(Cancellation, selection: "partial");

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        Assert.Equal("completed", (await database.AuditsAsync(Cancellation))[^1].Status);
        Assert.Equal(1L, await database.CountAsync("public.catalog_prints", Cancellation));
    }

    [Fact]
    public async Task AChangedSeedReimportsAndForceReimportsAMatchingSeed()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(MiniCards, MiniSets);
        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        // Each run a minute later, so the latest completed import is unambiguous.
        database.WriteSeedBundle(MiniCards, MiniSets, sourceUpdatedAt: "2026-07-01T00:00:00Z");
        database.Clock.Now = FixedNow.AddMinutes(1);
        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));
        database.Clock.Now = FixedNow.AddMinutes(2);
        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));
        database.Clock.Now = FixedNow.AddMinutes(3);
        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(true), Cancellation));

        Assert.Equal(
            ["completed", "completed", "completed"],
            (await database.AuditsAsync(Cancellation)).Select(audit => audit.Status));
    }

    [Fact]
    public async Task ALockWaitThatExpiresExitsOneAndMarksTheAuditFailed()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(MiniCards, MiniSets);
        database.Bootstrap.LockMaxWait = TimeSpan.FromMilliseconds(300);

        int exit;
        await using (await database.HoldWriteLockAsync(Cancellation))
        {
            exit = await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation);
        }

        Assert.Equal(1, exit);
        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal("failed", audit.Status);
        Assert.Contains("catalog write lock", audit.ErrorSummary, StringComparison.Ordinal);
        Assert.Equal(0L, await database.CountAsync("public.catalog_prints", Cancellation));
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1562);
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1565);
    }

    [Fact]
    public async Task BootstrapRefusesToRunBeforeTheGuardOpensTheGate()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await using var database = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation, runGuard: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));
    }

    [Fact]
    public async Task TheCommittedSeedBootstrapsWithItsManifestCounts()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation, seedDirectory: CommittedSeedDirectory());

        Assert.Equal(0, await database.Bootstrap.RunAsync(new CatalogBootstrapArguments(false), Cancellation));

        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(CommittedSeedDirectory(), "default_cards_seed_manifest.json")));
        int Count(string name) => manifest.RootElement.GetProperty(name).GetInt32();
        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(
            ("completed", Count("print_count"), Count("print_count"), Count("oracle_count"), Count("standard_family_print_count"), Count("set_count"), 0),
            (audit.Status, audit.PrintCount!.Value, audit.CardCount!.Value, audit.OracleCount!.Value, audit.StandardFamilyPrintCount!.Value, audit.SetCount!.Value, audit.SkippedCount));
        Assert.Equal(manifest.RootElement.GetProperty("sets_digest").GetString(), audit.SetsDigest);
        Assert.Equal((long)Count("print_count"), await database.CountAsync("public.catalog_prints", Cancellation));
        Assert.Equal((long)Count("oracle_count"), await database.CountAsync("public.catalog_oracle_cards", Cancellation));
        Assert.Equal((long)Count("set_count"), await database.CountAsync("public.catalog_sets", Cancellation));
        Assert.Equal(0L, await database.CountAsync("public.catalog_oracle_cards WHERE featured_print_id IS NULL", Cancellation));
        Assert.Equal(0L, await database.CountAsync("public.catalog_prints WHERE variation_root_print_id IS NULL", Cancellation));
    }
}
