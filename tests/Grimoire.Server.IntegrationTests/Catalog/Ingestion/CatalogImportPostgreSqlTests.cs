using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// The database half of the import engine against PostgreSQL: the audit
/// lifecycle, staging, the finalize order, stale deletion, the no-op and skip rules before
/// and under the catalog write lock, and the failure rules of each phase.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogImportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string OracleA = "b1000000-0000-4000-8000-000000000001";
    private const string OracleB = "b1000000-0000-4000-8000-000000000002";
    private const string PrintA1 = "c1000000-0000-4000-8000-000000000001";
    private const string PrintA2 = "c1000000-0000-4000-8000-000000000002";
    private const string PrintB1 = "c1000000-0000-4000-8000-000000000003";
    private const string PrintB2 = "c1000000-0000-4000-8000-000000000004";

    private static readonly DateTimeOffset SetsDate = new(2026, 11, 19, 8, 0, 0, TimeSpan.Zero);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static byte[] SetsBody(params string[] codes) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["object"] = "list", ["data"] = new JsonArray([.. codes.Select(code => (JsonNode)Set(code))]) }.ToJsonString());

    private static byte[] Cards(params JsonObject[] cards) => JsonArray(cards);

    [Fact]
    public async Task ALiveSnapshotReplacesTheCatalogDeletesStaleRowsAndRecordsItsProvenance()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA, "Alpha"), Card(PrintB1, OracleB, "Beta", set: "lea")), SetsBody("ldg", "lea"));
        Assert.Equal(CatalogImportOutcome.Completed, (await database.SeedAsync(Cancellation)).Outcome);
        var firstInsertedAt = await database.ScalarAsync<DateTime>($"SELECT inserted_at FROM public.catalog_prints WHERE id = '{PrintA1}'", Cancellation);

        database.Clock.Now = FixedNow.AddHours(2);
        var sets = SetsBody("ldg", "neo");
        var cards = Cards(Card(PrintA1, OracleA, "Alpha Renamed"), Card(PrintA2, OracleA, "Alpha Renamed", set: "neo", collectorNumber: "7"));
        database.StubLiveSnapshot(cards, sets, setsDate: SetsDate);

        var result = await database.SnapshotAsync(Cancellation);

        Assert.Equal(CatalogImportOutcome.Completed, result.Outcome);
        Assert.Equal([PrintA1, PrintA2], await database.PrintIdsAsync(Cancellation));
        Assert.Equal(1L, await database.CountAsync("public.catalog_oracle_cards", Cancellation));
        Assert.Equal("LDG,NEO", await database.ScalarAsync<string>("SELECT string_agg(code, ',' ORDER BY code) FROM public.catalog_sets", Cancellation));
        Assert.Equal("Alpha Renamed", await database.ScalarAsync<string>($"SELECT name FROM public.catalog_oracle_cards WHERE id = '{OracleA}'", Cancellation));
        Assert.Equal(2, await database.ScalarAsync<int>($"SELECT print_count FROM public.catalog_oracle_cards WHERE id = '{OracleA}'", Cancellation));

        // Upserts keep inserted_at and move updated_at.
        Assert.Equal(firstInsertedAt, await database.ScalarAsync<DateTime>($"SELECT inserted_at FROM public.catalog_prints WHERE id = '{PrintA1}'", Cancellation));
        Assert.Equal(CatalogImportDatabase.Seconds(FixedNow.AddHours(2)), await database.ScalarAsync<DateTime>($"SELECT updated_at FROM public.catalog_prints WHERE id = '{PrintA1}'", Cancellation));
        Assert.Equal(1L, await database.ScalarAsync<long>($"SELECT count(DISTINCT catalog_import_id) FROM public.catalog_prints", Cancellation));

        var audit = (await database.AuditsAsync(Cancellation))[^1];
        var started = CatalogImportDatabase.Seconds(FixedNow.AddHours(2));
        Assert.Equal(
            new CatalogAuditRow(
                result.ImportId!.Value,
                "snapshot",
                "completed",
                "full_default_cards",
                CatalogImportDatabase.BulkUri,
                new DateTime(2026, 11, 20, 9, 10, 11),
                cards.Length,
                "https://api.scryfall.com/sets",
                new DateTime(2026, 11, 19, 8, 0, 0),
                Convert.ToHexStringLower(SHA256.HashData(sets)),
                2,
                1,
                2,
                audit.StandardFamilyPrintCount,
                2,
                0,
                null,
                null,
                started,
                started,
                started,
                started,
                null),
            audit);
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1560);
    }

    [Fact]
    public async Task ALocalCardFileWithoutASetsFilePairsWithTheSetSeedAndSkipsInvalidRows()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        var seedSets = SetsBody("ldg");
        database.WriteSeedBundle(Cards(), seedSets);
        var invalid = Card(PrintB1, OracleB, extra: new Dictionary<string, JsonNode?> { ["name"] = null });
        var file = database.WriteImportFile("cards.json", Cards(Card(PrintA1, OracleA, "Alpha"), invalid));

        var result = await database.SnapshotAsync(Cancellation, fromFile: file);

        Assert.Equal(CatalogImportOutcome.Completed, result.Outcome);
        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal("completed", audit.Status);
        Assert.Equal("file://" + file, audit.DownloadUri);
        Assert.Equal(new FileInfo(file).Length, audit.Size);
        Assert.Equal("https://api.scryfall.com/sets", audit.SetsSourceUri);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(seedSets)), audit.SetsDigest);
        Assert.Equal(1, audit.SkippedCount);
        Assert.Equal("1 missing name", audit.WarningSummary);
        Assert.Equal(1, audit.PrintCount);
        Assert.Empty(database.Scryfall.Requests);
    }

    [Fact]
    public async Task ReversiblePrintsImportUnderTheirFacesOracleIdAndAreNotFeaturedOverAnOrdinaryPrint()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(), SetsBody("ecl", "sld", "c18"));
        var file = database.WriteImportFile("cards.json", Cards(ReversibleCards()));

        await database.SnapshotAsync(Cancellation, fromFile: file);

        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(("completed", 3, 0), (audit.Status, audit.PrintCount!.Value, audit.SkippedCount));
        Assert.Equal(2, await database.ScalarAsync<int>("SELECT count(*)::int FROM public.catalog_oracle_cards", Cancellation));
        Assert.Null(audit.WarningSummary);
        Assert.Equal(
            $"{ReversibleIds.OvergrownTombOracle}|Overgrown Tomb // Overgrown Tomb|{{\"Overgrown Tomb\"}}|reversible_card",
            await database.ScalarAsync<string>(
                $"SELECT concat_ws('|', oracle_card_id, name, face_names, layout) FROM public.catalog_prints WHERE id = '{ReversibleIds.OvergrownTombEcl350}'",
                Cancellation));
        // Estrid's concept features the ordinary print and takes its name and payload.
        Assert.Equal(
            $"{ReversibleIds.EstridC18}|Estrid, the Masked|normal|2",
            await database.ScalarAsync<string>(
                $"SELECT concat_ws('|', featured_print_id, name, payload->>'layout', print_count) FROM public.catalog_oracle_cards WHERE id = '{ReversibleIds.EstridOracle}'",
                Cancellation));
    }

    [Fact]
    public async Task DuplicatePrintIdsKeepTheLastOccurrenceAndCountOnce()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(), SetsBody("ldg"));
        var file = database.WriteImportFile("cards.json", Cards(
            Card(PrintA1, OracleA, "First"),
            Card(PrintA2, OracleA, "Other", collectorNumber: "2"),
            Card(PrintA1, OracleA, "Last")));

        await database.SnapshotAsync(Cancellation, fromFile: file);

        Assert.Equal("Last", await database.ScalarAsync<string>($"SELECT name FROM public.catalog_prints WHERE id = '{PrintA1}'", Cancellation));
        Assert.Equal(2, await database.ScalarAsync<int>($"SELECT print_count FROM public.catalog_oracle_cards WHERE id = '{OracleA}'", Cancellation));
        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal((2, 2, 0), (audit.PrintCount!.Value, audit.CardCount!.Value, audit.SkippedCount));
    }

    [Fact]
    public async Task AStreamDecodeFailureMarksTheAuditFailedDiscardsStagingAndKeepsTheCatalog()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA, "Alpha")), SetsBody("ldg"));
        await database.SeedAsync(Cancellation);
        var before = await database.CatalogDigestAsync(Cancellation);
        database.Clock.Now = FixedNow.AddMinutes(1);
        var valid = Card(PrintB1, OracleB, "Beta").ToJsonString();
        var file = database.WriteImportFile("broken.json.gz", Gzip(Encoding.UTF8.GetBytes($"[{valid}, {{\"id\": ")));

        await Assert.ThrowsAsync<CatalogSourceFormatException>(() => database.SnapshotAsync(Cancellation, fromFile: file));

        var audit = (await database.AuditsAsync(Cancellation))[^1];
        Assert.Equal("failed", audit.Status);
        Assert.NotNull(audit.FinishedAt);
        Assert.False(string.IsNullOrEmpty(audit.ErrorSummary));
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));
        Assert.Equal(0L, await database.CountAsync("pg_catalog.pg_class WHERE relname LIKE 'catalog_stage_%'", Cancellation));
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1561);
    }

    [Fact]
    public async Task ASetRowWithoutACodeRollsBackTheWholeFinalizeAndMarksTheAuditFailed()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA, "Alpha")), SetsBody("ldg"));
        await database.SeedAsync(Cancellation);
        var before = await database.CatalogDigestAsync(Cancellation);
        database.Clock.Now = FixedNow.AddMinutes(1);
        var sets = Encoding.UTF8.GetBytes(new JsonObject
        {
            ["data"] = new JsonArray(Set("ldg"), new JsonObject { ["object"] = "set", ["id"] = Guid.NewGuid().ToString(), ["name"] = "No Code", ["set_type"] = "funny" })
        }.ToJsonString());
        var cardFile = database.WriteImportFile("cards.json", Cards(Card(PrintB1, OracleB, "Beta")));
        var setsFile = database.WriteImportFile("sets.json", sets);

        await Assert.ThrowsAsync<Npgsql.PostgresException>(() => database.SnapshotAsync(Cancellation, fromFile: cardFile, setsFromFile: setsFile));

        var audit = (await database.AuditsAsync(Cancellation))[^1];
        Assert.Equal("failed", audit.Status);
        Assert.Contains("code", audit.ErrorSummary, StringComparison.Ordinal);
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));
        Assert.Equal(0L, await database.ScalarAsync<long>("SELECT count(*) FROM pg_catalog.pg_locks WHERE locktype = 'advisory'", Cancellation));
    }

    [Fact]
    public async Task ASetSourceParseFailureMarksTheAuditFailed()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        var cardFile = database.WriteImportFile("cards.json", Cards(Card(PrintA1, OracleA)));
        var setsFile = database.WriteImportFile("sets.json", "{\"data\": [{\"code\": "u8.ToArray());

        await Assert.ThrowsAsync<CatalogSourceFormatException>(() => database.SnapshotAsync(Cancellation, fromFile: cardFile, setsFromFile: setsFile));

        var audit = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal("failed", audit.Status);
        Assert.Equal(0L, await database.CountAsync("public.catalog_prints", Cancellation));
    }

    [Fact]
    public async Task AMetadataFailureLeavesNoAuditAndADownloadFailureLeavesTheStartedAuditUnfinished()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA, "Alpha")), SetsBody("ldg"));
        Assert.Equal(CatalogImportOutcome.Completed, (await database.SeedAsync(Cancellation)).Outcome);
        var seed = Assert.Single(await database.AuditsAsync(Cancellation));
        var before = await database.CatalogDigestAsync(Cancellation);
        database.Clock.Now = FixedNow.AddMinutes(1);
        database.Scryfall.Json("/bulk-data", "{}"u8.ToArray(), status: HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAnyAsync<Exception>(() => database.SnapshotAsync(Cancellation));
        Assert.Equal(seed, Assert.Single(await database.AuditsAsync(Cancellation)));
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));

        database.StubLiveSnapshot(Cards(Card(PrintB1, OracleB, "Beta")), SetsBody("ldg", "lea"));
        database.Scryfall.Route(CatalogImportDatabase.BulkPath, _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await Assert.ThrowsAnyAsync<Exception>(() => database.SnapshotAsync(Cancellation));
        var audits = await database.AuditsAsync(Cancellation);
        Assert.Equal(2, audits.Count);
        Assert.Equal(seed, audits[0]);
        var audit = audits[1];
        Assert.Equal(("snapshot", "started", (DateTime?)null, (string?)null), (audit.SourceKind, audit.Status, audit.FinishedAt, audit.ErrorSummary));
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));
        Assert.Equal([PrintA1], await database.PrintIdsAsync(Cancellation));
    }

    [Fact]
    public async Task AnUnchangedLiveSourceIsSkippedAndAForcedRunReusesTheCachedFile()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.StubLiveSnapshot(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"), setsDate: SetsDate);
        await database.SnapshotAsync(Cancellation);
        var before = await database.CatalogDigestAsync(Cancellation);
        database.Clock.Now = FixedNow.AddMinutes(5);

        var skipped = await database.SnapshotAsync(Cancellation);

        Assert.Equal(CatalogImportOutcome.Skipped, skipped.Outcome);
        var audit = (await database.AuditsAsync(Cancellation))[^1];
        var at = CatalogImportDatabase.Seconds(FixedNow.AddMinutes(5));
        Assert.Equal(
            ("skipped", at, (DateTime?)at, 0, 0, 0, 0, 0, 0, (string?)null),
            (audit.Status, audit.StartedAt, audit.FinishedAt, audit.SetCount!.Value, audit.OracleCount!.Value, audit.PrintCount!.Value,
                audit.StandardFamilyPrintCount!.Value, audit.CardCount!.Value, audit.SkippedCount, audit.WarningSummary));
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));
        Assert.Single(database.Scryfall.Requests, request => request.RequestUri!.AbsolutePath == CatalogImportDatabase.BulkPath);

        var forced = await database.SnapshotAsync(Cancellation, force: true);

        Assert.Equal(CatalogImportOutcome.Completed, forced.Outcome);
        Assert.Single(database.Scryfall.Requests, request => request.RequestUri!.AbsolutePath == CatalogImportDatabase.BulkPath);
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1551);
    }

    [Fact]
    public async Task ALatestSnapshotWithoutASourceTimestampNeverMatches()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.StubLiveSnapshot(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"), updatedAt: null);
        await database.SnapshotAsync(Cancellation);

        var second = await database.SnapshotAsync(Cancellation);

        Assert.Equal(CatalogImportOutcome.Completed, second.Outcome);
        Assert.All(await database.AuditsAsync(Cancellation), audit => Assert.Equal(("completed", (DateTime?)null), (audit.Status, audit.SourceUpdatedAt)));
    }

    [Fact]
    public async Task AnUnchangedSourceFoundUnderTheWriteLockConvertsTheStartedAuditToSkipped()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.StubLiveSnapshot(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"));
        var before = await database.CatalogDigestAsync(Cancellation);

        Task<CatalogImportResult> import;
        await using (await database.HoldWriteLockAsync(Cancellation))
        {
            import = database.SnapshotAsync(Cancellation);
            await database.WaitForLockWaiterAsync(Cancellation);
            database.Clock.Now = FixedNow.AddMinutes(1);
            await database.InsertCompletedLikeStartedAsync(Cancellation);
        }

        var result = await import;

        Assert.Equal(CatalogImportOutcome.Skipped, result.Outcome);
        var own = Assert.Single(await database.AuditsAsync(Cancellation), audit => audit.Id == result.ImportId);
        Assert.Equal(
            ("skipped", (DateTime?)own.StartedAt, 0, 0, 0, 0, 0, 0, (string?)null, CatalogImportDatabase.Seconds(FixedNow.AddMinutes(1))),
            (own.Status, own.FinishedAt, own.SetCount!.Value, own.OracleCount!.Value, own.PrintCount!.Value,
                own.StandardFamilyPrintCount!.Value, own.CardCount!.Value, own.SkippedCount, own.WarningSummary, own.UpdatedAt));
        Assert.Equal(before, await database.CatalogDigestAsync(Cancellation));
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1558);
    }

    [Fact]
    public async Task ABootstrapThatFindsACompletedSnapshotUnderTheLockDeletesItsOwnStartedAudit()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"));

        Task<CatalogImportResult> bootstrap;
        await using (await database.HoldWriteLockAsync(Cancellation))
        {
            bootstrap = database.SeedAsync(Cancellation);
            await database.WaitForLockWaiterAsync(Cancellation);
            Assert.Equal("started", Assert.Single(await database.AuditsAsync(Cancellation)).Status);
            await database.InsertCompletedSnapshotAsync(Cancellation);
        }

        var result = await bootstrap;

        Assert.Equal(CatalogImportOutcome.NoOp, result.Outcome);
        var remaining = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(("snapshot", "completed"), (remaining.SourceKind, remaining.Status));
        Assert.Equal(0L, await database.CountAsync("public.catalog_prints", Cancellation));
    }

    [Fact]
    public async Task ACardPayloadIsStoredInShortestFloatForm()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.WriteSeedBundle(Cards(), SetsBody("ldg"));
        var file = database.WriteImportFile("cards.json", Encoding.UTF8.GetBytes(
            $$"""[{"object":"card","id":"{{PrintA1}}","oracle_id":"{{OracleA}}","name":"Alpha","set":"ldg","collector_number":"1","cmc":3.0,"edhrec":1000000.0,"tiny":1e-05,"exp":1E2,"text":"café \"q\""}]"""));

        await database.SnapshotAsync(Cancellation, fromFile: file);

        // Floats are re-encoded in the shortest round-trip form, whose text sets the
        // numeric scale jsonb keeps: 1000000.0 is stored as 1.0e6.
        Assert.Equal(
            "3.0|1000000|0.000010|100.0|café \"q\"",
            await database.ScalarAsync<string>(
                $"SELECT concat_ws('|', payload->'cmc', payload->'edhrec', payload->'tiny', payload->'exp', payload->>'text') FROM public.catalog_prints WHERE id = '{PrintA1}'",
                Cancellation));
        Assert.Equal(
            await database.ScalarAsync<string>($"SELECT payload::text FROM public.catalog_prints WHERE id = '{PrintA1}'", Cancellation),
            await database.ScalarAsync<string>($"SELECT payload::text FROM public.catalog_oracle_cards WHERE id = '{OracleA}'", Cancellation));
    }

    [Fact]
    public async Task TheFailureSummaryIsBoundedAndOnlyAStartedAuditIsMarked()
    {
        await using var database = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        database.StubLiveSnapshot(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"));
        database.Scryfall.Route(CatalogImportDatabase.BulkPath, _ => new HttpResponseMessage(HttpStatusCode.NotFound));
        await Assert.ThrowsAnyAsync<Exception>(() => database.SnapshotAsync(Cancellation));
        var started = Assert.Single(await database.AuditsAsync(Cancellation));

        await CatalogImportAudits.MarkFailedAsync(fixture.WebConnectionString, started.Id, new string('x', 5000), new DateTime(2026, 11, 20, 13, 0, 0));
        await CatalogImportAudits.MarkFailedAsync(fixture.WebConnectionString, started.Id, "second", new DateTime(2026, 11, 20, 14, 0, 0));

        var failed = Assert.Single(await database.AuditsAsync(Cancellation));
        Assert.Equal(("failed", CatalogAuditText.MaxErrorSummaryLength, (DateTime?)new DateTime(2026, 11, 20, 13, 0, 0)), (failed.Status, failed.ErrorSummary!.Length, failed.FinishedAt));
    }

    [Fact]
    public async Task AnImportIsRefusedBeforeAnyAuditWhenTheGateIsClosed()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await using var database = await CatalogImportDatabase.ConnectAsync(fixture, Cancellation, runGuard: false);
        database.WriteSeedBundle(Cards(Card(PrintA1, OracleA)), SetsBody("ldg"));

        await Assert.ThrowsAsync<CatalogImportRefusedException>(() => database.SeedAsync(Cancellation));

        Assert.Empty(await database.AuditsAsync(Cancellation));
        Assert.Contains(database.Logs.Entries, entry => entry.EventId.Id == 1563);
    }
}
