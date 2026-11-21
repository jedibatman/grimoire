using System.Data;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Summaries.RecurringWorkSeed;

namespace Grimoire.Server.IntegrationTests.Catalog.Pricing;

/// <summary>
/// The pricing refresh (design Decision 9) against PostgreSQL: the readiness, fetch, and skip
/// audits, the change predicate, the counts, chunking, the write lock, and the job handler.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogPricingRefreshPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid ImportId = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    private static readonly Guid PrintA = Guid.Parse("20000000-0000-0000-0000-00000000000a");
    private static readonly Guid PrintB = Guid.Parse("20000000-0000-0000-0000-00000000000b");
    private static readonly Guid PrintC = Guid.Parse("20000000-0000-0000-0000-00000000000c");
    private static readonly Guid RemoteOnly = Guid.Parse("20000000-0000-0000-0000-00000000000d");
    private static readonly DateTime Seeded = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Baseline "Pricing refresh runs against a ready catalog".</summary>
    [Fact]
    public async Task ReadyCatalogUpdatesChangedPrintsAndRecordsCompletedCounts()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var unchangedB = Card(PrintB, usd: "2.00");
        await SeedReadyCatalogAsync(
            host,
            Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()),
            Print(PrintB, usd: 2.00m, nonfoil: true, payload: unchangedB.ToJsonString()),
            Print(PrintC, usd: 3.00m, nonfoil: true, payload: Card(PrintC, usd: "3.00").ToJsonString()));
        host.Scryfall.BulkFilePath = host.WriteCardFile(
            "default-cards.json",
            Card(PrintA, usd: "1.25", usdFoil: "4.00", finishes: ["nonfoil", "foil"]),
            unchangedB,
            Card(RemoteOnly, usd: "9.99"));

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Completed, audit.Status);
        Assert.Equal((2, 1, 1), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        var stored = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(CatalogAuditStatuses.Completed, stored.Status);
        Assert.Equal((2, 1, 1), (stored.MatchedPrintCount, stored.UpdatedPrintCount, stored.MissingPrintCount));
        Assert.Equal("https://data.scryfall.io/default-cards/default-cards-1.json", stored.DownloadUri);
        Assert.Equal(new DateTime(2026, 5, 31, 9, 0, 0), stored.SourceUpdatedAt);
        Assert.Equal(1000, stored.Size);
        Assert.Equal((Now, Now), (stored.StartedAt, stored.FinishedAt!.Value));
        Assert.Null(stored.TargetJobId);
        Assert.Equal(1, host.Scryfall.Downloads);

        var a = await host.PrintAsync(PrintA);
        Assert.Equal((1.25m, 4.00m), (a.PriceUsd, a.PriceUsdFoil));
        Assert.True(a.IsNonfoilAvailable && a.IsFoilAvailable && !a.IsEtchedAvailable);
        Assert.Equal(Now, a.UpdatedAt);
        var payload = JsonNode.Parse(a.Payload)!;
        Assert.Equal("1.25", (string?)payload["prices"]!["usd"]);
        Assert.Equal("card", (string?)payload["object"]);

        Assert.Equal(Seeded, (await host.PrintAsync(PrintB)).UpdatedAt);
        Assert.Equal((3.00m, Seeded), ((await host.PrintAsync(PrintC)).PriceUsd, (await host.PrintAsync(PrintC)).UpdatedAt));
        Assert.Single(host.Events(1580));
    }

    /// <summary>Design Decision 10, "Scryfall bulk format": a JSON Lines bulk file prices the catalog.</summary>
    [Fact]
    public async Task AJsonLinesBulkFileUpdatesPricesAndRecordsItsPairedProvenance()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        const string Uri = "https://data.scryfall.io/default-cards/default-cards-20261121100620.jsonl.gz";
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk(Uri, "2026-11-21T10:06:20.089+00:00", 81_290_055, jsonLines: true);
        host.Scryfall.BulkFilePath = host.WriteJsonLinesCardFile("default-cards-20261121100620.jsonl.gz", Card(PrintA, usd: "1.75"));

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal((CatalogAuditStatuses.Completed, 1, 1), (audit.Status, audit.MatchedPrintCount, audit.UpdatedPrintCount));
        var stored = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal((Uri, 81_290_055L), (stored.DownloadUri, stored.Size));
        Assert.Equal(1.75m, (await host.PrintAsync(PrintA)).PriceUsd);
    }

    /// <summary>Baseline "Pricing refresh is unchanged".</summary>
    [Fact]
    public async Task UnforcedRemoteRefreshMatchingTheLatestSuccessRecordsASkippedAudit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "completed", RecurringWorkTestHost.Start.AddHours(-30), RecurringWorkTestHost.Start.AddHours(-29)));
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "failed", RecurringWorkTestHost.Start.AddHours(-2), RecurringWorkTestHost.Start.AddHours(-2), downloadUri: "https://other.example/x.json"));

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Skipped, audit.Status);
        Assert.Equal(audit.StartedAt, audit.FinishedAt);
        Assert.Null(audit.MatchedPrintCount);
        Assert.Equal(0, host.Scryfall.Downloads);
        Assert.Equal(Seeded, (await host.PrintAsync(PrintA)).UpdatedAt);
        Assert.Equal(3, (await host.PricingAuditsAsync()).Count);
        Assert.Single(host.Events(1581));
    }

    [Fact]
    public async Task ADifferentSourceSizeOrTimestampIsNotSkipped()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "skipped", RecurringWorkTestHost.Start.AddHours(-3), RecurringWorkTestHost.Start.AddHours(-3), size: 999));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "1.00"));

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Completed, audit.Status);
        Assert.Equal((1, 0, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
    }

    /// <summary>Target scenario "Pricing reruns on unchanged prices", and decimal comparison.</summary>
    [Fact]
    public async Task ForcedRerunOnUnchangedPricesUpdatesNothing()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var a = Card(PrintA, usd: "1.0", eur: "0.90");
        var b = Card(PrintB, usd: null, finishes: ["foil", "etched"]);
        await SeedReadyCatalogAsync(
            host,
            Print(PrintA, usd: 1.00m, eur: 0.9m, nonfoil: true, payload: a.ToJsonString()),
            Print(PrintB, foil: true, etched: true, payload: b.ToJsonString()));
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "completed", RecurringWorkTestHost.Start.AddHours(-1), RecurringWorkTestHost.Start.AddHours(-1)));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", a, b);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Completed, audit.Status);
        Assert.Equal((2, 0, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        Assert.Equal(Seeded, (await host.PrintAsync(PrintA)).UpdatedAt);
        Assert.Equal(Seeded, (await host.PrintAsync(PrintB)).UpdatedAt);
    }

    /// <summary>Target scenario "Only a merged payload key changes".</summary>
    [Fact]
    public async Task OnlyAMergedPayloadKeyChangingCountsAsUpdated()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var stored = Card(PrintA, usd: "1.00");
        stored["artist"] = "Stored Artist";
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: stored.ToJsonString()));
        var source = Card(PrintA, usd: "1.00", extraPrices: new JsonObject { ["tix"] = null, ["usd_etched"] = null });
        source["artist"] = "Source Artist";
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", source);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);

        Assert.Equal((1, 1, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        var print = await host.PrintAsync(PrintA);
        Assert.Equal(Now, print.UpdatedAt);
        Assert.Equal(1.00m, print.PriceUsd);
        var payload = JsonNode.Parse(print.Payload)!;
        Assert.True(JsonNode.DeepEquals(source["prices"], payload["prices"]));
        Assert.Equal("Stored Artist", (string?)payload["artist"]);
    }

    [Fact]
    public async Task AFinishFlagChangeAloneCountsAsUpdated()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var card = Card(PrintA, usd: "1.00");
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: false, payload: card.ToJsonString()));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", card);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);

        Assert.Equal(1, audit.UpdatedPrintCount);
        Assert.True((await host.PrintAsync(PrintA)).IsNonfoilAvailable);
    }

    /// <summary>Target scenario "Pricing runs against a catalog that is not ready".</summary>
    [Fact]
    public async Task NotReadyCatalogRecordsAFailedAuditAndUpdatesNoPrint()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(ImportId, setCount: 0) + Oracle() + Print(PrintA, usd: 1.00m));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "5.00"));

        var exception = await Assert.ThrowsAsync<CatalogPricingRefreshException>(() =>
            host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation));

        var audit = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(CatalogAuditStatuses.Failed, audit.Status);
        Assert.Equal(CatalogPricingRefresher.NotReadyMessage, audit.ErrorSummary);
        Assert.Equal(CatalogPricingRefresher.NotReadyMessage, exception.Message);
        Assert.Null(audit.DownloadUri);
        Assert.Null(audit.SourceUpdatedAt);
        Assert.Null(audit.Size);
        Assert.Equal((Now, Now), (audit.StartedAt, audit.FinishedAt!.Value));
        Assert.Equal(0, host.Scryfall.BulkFetches);
        Assert.Equal((1.00m, Seeded), ((await host.PrintAsync(PrintA)).PriceUsd, (await host.PrintAsync(PrintA)).UpdatedAt));
    }

    [Fact]
    public async Task DatasetFetchFailureRecordsAFailedAuditWithoutSourceFields()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        host.Scryfall.BulkFailure = new ScryfallSourceException("Scryfall /bulk-data returned 503.");

        await Assert.ThrowsAsync<CatalogPricingRefreshException>(() =>
            host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation));

        var audit = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(CatalogAuditStatuses.Failed, audit.Status);
        Assert.Equal("Scryfall /bulk-data returned 503.", audit.ErrorSummary);
        Assert.Null(audit.DownloadUri);
        Assert.Contains(host.Events(1582), static entry => entry.Message.Contains("stage=fetch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task NoLocalPrintsFailsTheStartedAudit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(ImportId));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "5.00"));

        await Assert.ThrowsAsync<CatalogPricingRefreshException>(() =>
            host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation));

        var audit = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(CatalogAuditStatuses.Failed, audit.Status);
        Assert.Equal(CatalogPricingRefresher.NoPrintsMessage, audit.ErrorSummary);
        Assert.Equal("https://data.scryfall.io/default-cards/default-cards-1.json", audit.DownloadUri);
    }

    [Theory]
    [InlineData("download")]
    [InlineData("format")]
    public async Task ASourceFailureAfterTheStartedAuditFailsIt(string failure)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        if (failure == "format")
        {
            host.Scryfall.BulkFilePath = Path.Combine(host.Directory, "broken.json");
            await File.WriteAllTextAsync(host.Scryfall.BulkFilePath, "{\"not\": \"an array\"}", Cancellation);
        }

        await Assert.ThrowsAsync<CatalogPricingRefreshException>(() =>
            host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation));

        var audit = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(CatalogAuditStatuses.Failed, audit.Status);
        Assert.False(string.IsNullOrWhiteSpace(audit.ErrorSummary));
        Assert.NotNull(audit.FinishedAt);
        Assert.Equal(Seeded, (await host.PrintAsync(PrintA)).UpdatedAt);
    }

    [Fact]
    public async Task ChunksCountMatchesAcrossChunksAndMissingIsLocalMinusMatched()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(ImportId) + Oracle() + $"""
            INSERT INTO public.catalog_prints
                (id, oracle_card_id, game, provider, name, set_code, set_name, collector_number, search_text, payload,
                 inserted_at, updated_at, price_usd)
            SELECT ('30000000-0000-0000-0000-' || lpad(n::text, 12, '0'))::uuid, '{OracleId}', 'mtg', 'scryfall', 'Card',
                   'TST', 'Test Set', n::text, 'card', '{"{}"}'::jsonb, TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00', 1.00
            FROM generate_series(1, 260) AS n;
            """);
        var cards = Enumerable.Range(1, 300)
            .Select(static n => (JsonNode)Card(Guid.Parse($"30000000-0000-0000-0000-{n:D12}"), usd: n % 2 == 0 ? "1.00" : "2.00"))
            .Prepend(new JsonObject { ["object"] = "card" })
            .Append(JsonValue.Create("not an object")!)
            .ToArray();
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", cards);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        // Every matched print's payload gains the merged keys, so all 260 change.
        Assert.Equal((260, 260, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        Assert.Equal(130L, await host.ScalarAsync<long>("SELECT count(*) FROM public.catalog_prints WHERE price_usd = 2.00"));

        host.Scryfall.BulkFilePath = host.WriteCardFile("fewer.json", [.. cards.Take(101)]);
        var second = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);
        Assert.Equal((100, 0, 160), (second.MatchedPrintCount, second.UpdatedPrintCount, second.MissingPrintCount));
    }

    /// <summary>
    /// Decision 10 "Duplicate print ids in a pricing source": the last occurrence is applied
    /// and each print id counts once toward matched and updated, within a chunk and across
    /// chunks, where Phoenix counted each occurrence.
    /// </summary>
    [Fact]
    public async Task ADuplicatePrintIdCountsOnceAndItsLastOccurrenceIsApplied()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(
            host,
            Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()),
            Print(PrintB, usd: 1.00m, nonfoil: true, payload: Card(PrintB, usd: "1.00").ToJsonString()));
        var filler = Enumerable.Range(1, CatalogPricingRefresher.ChunkSize)
            .Select(static n => (JsonNode)Card(Guid.Parse($"40000000-0000-0000-0000-{n:D12}"), usd: "9.99"));
        host.Scryfall.BulkFilePath = host.WriteCardFile(
            "duplicates.json",
            [
                Card(PrintA, usd: "2.00"),
                Card(PrintB, usd: "5.00"),
                Card(PrintB, usd: "6.00"),
                .. filler,
                Card(PrintA, usd: "3.00")
            ]);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);

        Assert.Equal((2, 2, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        var stored = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal((2, 2, 0), (stored.MatchedPrintCount, stored.UpdatedPrintCount, stored.MissingPrintCount));
        Assert.Equal(3.00m, (await host.PrintAsync(PrintA)).PriceUsd);
        Assert.Equal(6.00m, (await host.PrintAsync(PrintB)).PriceUsd);
    }

    /// <summary>
    /// Decision 10 "Payload price equality": merged payload keys compare under <c>jsonb</c>
    /// equality, so a source <c>1.0</c> equals a stored <c>1</c> and the row is not updated,
    /// where Phoenix's map equality counted it.
    /// </summary>
    [Fact]
    public async Task JsonbEqualityTreatsOnePointZeroAsOne()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        var stored = Card(PrintA, usd: "1.00", extraPrices: new JsonObject { ["custom"] = 1 });
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: stored.ToJsonString()));
        var source = stored.ToJsonString().Replace("\"custom\":1", "\"custom\":1.0", StringComparison.Ordinal);
        Assert.Contains("\"custom\":1.0", source, StringComparison.Ordinal);
        var path = Path.Combine(host.Directory, "one-point-zero.json");
        await File.WriteAllTextAsync(path, "[" + source + "]", Cancellation);
        host.Scryfall.BulkFilePath = path;

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);

        Assert.Equal((1, 0, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        Assert.Equal(Seeded, (await host.PrintAsync(PrintA)).UpdatedAt);
    }

    /// <summary>
    /// Decision 10 "Missing pricing timestamp": a null remote <c>updated_at</c> never matches a
    /// stored one, so the unforced refresh proceeds, where Phoenix raised.
    /// </summary>
    [Fact]
    public async Task ANullRemoteSourceTimestampNeverMatchesAStoredOne()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        await host.SeedAsync(PricingRefresh(Guid.NewGuid(), "completed", RecurringWorkTestHost.Start.AddHours(-1), RecurringWorkTestHost.Start.AddHours(-1)));
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk("https://data.scryfall.io/default-cards/default-cards-1.json", null, 1000);
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "1.50"));

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Completed, audit.Status);
        Assert.Null(audit.SourceUpdatedAt);
        Assert.Equal((1, 1, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        Assert.Equal(1, host.Scryfall.Downloads);
    }

    /// <summary>Phoenix parity: a null stored and a null remote timestamp still match, so the refresh is skipped.</summary>
    [Fact]
    public async Task NullStoredAndRemoteSourceTimestampsStillMatch()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        await host.SeedAsync(
            PricingRefresh(Guid.NewGuid(), "completed", RecurringWorkTestHost.Start.AddHours(-1), RecurringWorkTestHost.Start.AddHours(-1)) +
            "UPDATE public.catalog_pricing_refreshes SET source_updated_at = NULL;");
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk("https://data.scryfall.io/default-cards/default-cards-1.json", null, 1000);

        var audit = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Skipped, audit.Status);
        Assert.Equal(0, host.Scryfall.Downloads);
    }

    /// <summary>
    /// A run whose started audit a stale scan has already failed keeps that <c>failed</c> row:
    /// its own completion only finishes a <c>started</c> audit.
    /// </summary>
    [Fact]
    public async Task ARunawayRunDoesNotOverwriteAStaleScansFailedAudit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "7.00"));

        await using var finalize = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await finalize.OpenAsync(Cancellation);
        await using var finalizing = await finalize.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
        await CatalogWriteLock.AcquireAsync(finalizing, Cancellation);

        var run = host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);
        await WaitForWriteLockWaiterAsync(run);
        Assert.Equal(CatalogAuditStatuses.Started, Assert.Single(await host.PricingAuditsAsync()).Status);
        await host.SeedAsync("UPDATE public.catalog_pricing_refreshes SET status = 'failed', error_summary = 'stale', finished_at = TIMESTAMP '2026-06-01 12:00:00';");

        await finalizing.RollbackAsync(Cancellation);
        var reported = await run.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);

        var stored = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal((CatalogAuditStatuses.Failed, "stale"), (stored.Status, stored.ErrorSummary));
        Assert.Null(stored.MatchedPrintCount);
        Assert.Equal((CatalogAuditStatuses.Failed, "stale"), (reported.Status, reported.ErrorSummary));
        Assert.DoesNotContain(host.Logs.Entries, static entry => entry.EventId.Id == 1580);
    }

    /// <summary>Target scenario "Pricing refresh starts while an import is finalizing".</summary>
    [Fact]
    public async Task PricingWaitsForTheCatalogWriteLockBeforeUpdatingAnyPrint()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "7.00"));

        await using var finalize = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await finalize.OpenAsync(Cancellation);
        await using var finalizing = await finalize.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
        await CatalogWriteLock.AcquireAsync(finalizing, Cancellation);

        var run = host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), Cancellation);
        await WaitForWriteLockWaiterAsync(run);

        Assert.False(run.IsCompleted);
        Assert.Equal(CatalogAuditStatuses.Started, Assert.Single(await host.PricingAuditsAsync()).Status);
        Assert.Equal(1.00m, (await host.PrintAsync(PrintA)).PriceUsd);

        await finalizing.RollbackAsync(Cancellation);
        var audit = await run.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        Assert.Equal((1, 1, 0), (audit.MatchedPrintCount, audit.UpdatedPrintCount, audit.MissingPrintCount));
        Assert.Equal(7.00m, (await host.PrintAsync(PrintA)).PriceUsd);
    }

    [Fact]
    public async Task ALocalFileIsReadInPlaceAndNeverSkipped()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m, nonfoil: true, payload: Card(PrintA, usd: "1.00").ToJsonString()));
        var file = host.WriteCardFile("local.json", Card(PrintA, usd: "3.00"));

        var first = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(FromFile: file), Cancellation);
        var second = await host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(FromFile: file), Cancellation);

        Assert.Equal(CatalogAuditStatuses.Completed, first.Status);
        Assert.Equal(CatalogAuditStatuses.Completed, second.Status);
        Assert.StartsWith("file://", first.DownloadUri, StringComparison.Ordinal);
        Assert.Equal(new FileInfo(file).Length, first.Size);
        Assert.Equal((1, 0), (second.MatchedPrintCount, second.UpdatedPrintCount));
        Assert.Equal(0, host.Scryfall.BulkFetches + host.Scryfall.Downloads);
    }

    /// <summary>Baseline "Work fails before domain audit creation": an unconfined file cancels with no audit.</summary>
    [Fact]
    public async Task HandlerCancelsAnUnconfinedFileWithNoAudit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        var outside = Path.Combine(Path.GetTempPath(), $"outside-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(outside, "[]", Cancellation);
        try
        {
            using var scope = host.Services.CreateScope();
            var handler = scope.ServiceProvider.GetRequiredService<CatalogPricingRefreshJobHandler>();

            var exception = await Assert.ThrowsAsync<InvalidJobArgumentsException>(() => handler.HandleAsync(
                Execution(7, new CatalogPricingRefreshJobArgs(FromFile: outside)),
                Cancellation));

            Assert.Equal("Invalid pricing refresh job args: from_file must be inside the import directory", exception.Message);
            Assert.DoesNotContain(outside, exception.Message, StringComparison.Ordinal);
            Assert.Empty(await host.PricingAuditsAsync());
        }
        finally
        {
            File.Delete(outside);
        }
    }

    [Fact]
    public async Task HandlerLinksTheAuditToItsJob()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        var file = host.WriteCardFile("local.json", Card(PrintA, usd: "3.00"));
        var job = await host.EnqueueAsync(
            CatalogJobKinds.PricingRefreshKind,
            new CatalogPricingRefreshJobArgs(FromFile: file),
            CatalogJobKinds.PricingRefreshUniqueKey(new CatalogPricingRefreshJobArgs(FromFile: file)));

        using var scope = host.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CatalogPricingRefreshJobHandler>().HandleAsync(
            Execution(job.Id, new CatalogPricingRefreshJobArgs(Force: true, FromFile: file)),
            Cancellation);

        var audit = Assert.Single(await host.PricingAuditsAsync());
        Assert.Equal(job.Id, audit.TargetJobId);
        Assert.Equal(CatalogAuditStatuses.Completed, audit.Status);
    }

    [Fact]
    public async Task CancellationWritesNoFurtherAudit()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await SeedReadyCatalogAsync(host, Print(PrintA, usd: 1.00m));
        host.Scryfall.BulkFilePath = host.WriteCardFile("cards.json", Card(PrintA, usd: "3.00"));

        await using var finalize = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await finalize.OpenAsync(Cancellation);
        await using var finalizing = await finalize.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
        await CatalogWriteLock.AcquireAsync(finalizing, Cancellation);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var run = host.Get<CatalogPricingRefresher>().RunAsync(new CatalogPricingRefreshRequest(Force: true), stop.Token);
        await WaitForWriteLockWaiterAsync(run);
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        await finalizing.RollbackAsync(Cancellation);
        Assert.Equal(CatalogAuditStatuses.Started, Assert.Single(await host.PricingAuditsAsync()).Status);
        Assert.Equal(1.00m, (await host.PrintAsync(PrintA)).PriceUsd);
    }

    /// <summary>
    /// Waits, on real time, until the run queues on the catalog write lock that the test
    /// holds; the run inserts its <c>started</c> audit before it asks for the lock.
    /// </summary>
    private async Task WaitForWriteLockWaiterAsync(Task run)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*) FROM pg_locks
            WHERE locktype = 'advisory' AND NOT granted
              AND classid = @high AND objid = @low AND objsubid = 1
            """,
            connection);
        command.Parameters.AddWithValue("high", (long)(CatalogWriteLock.Key >> 32));
        command.Parameters.AddWithValue("low", CatalogWriteLock.Key & 0xFFFFFFFF);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while ((long)(await command.ExecuteScalarAsync(Cancellation))! == 0)
        {
            Assert.False(run.IsCompleted, "The run finished before it waited on the write lock.");
            Assert.True(DateTimeOffset.UtcNow < deadline, "The run never waited on the write lock.");
            await Task.Delay(TimeSpan.FromMilliseconds(20), Cancellation);
        }
    }

    [Fact]
    public void DailyScheduleAndKindAreDeclared()
    {
        var schedule = CatalogJobKinds.DailyPricingSchedule();
        Assert.Equal(("daily-pricing", "0 0 0 * * ?", "catalog.pricing_refresh", "{\"force\":false}", ""), (schedule.Name, schedule.CronExpression, schedule.Kind, schedule.ArgsJson, schedule.UniqueKey));
        Assert.Equal(250, CatalogPricingRefresher.ChunkSize);
    }

    internal static JobExecution<TArgs> Execution<TArgs>(long jobId, TArgs args) =>
        new(jobId, "test", 1, 5, args, static (_, _) => Task.CompletedTask);

    private static Task SeedReadyCatalogAsync(RecurringWorkTestHost host, params string[] prints) =>
        host.SeedAsync(Import(ImportId) + Oracle() + string.Concat(prints));
}
