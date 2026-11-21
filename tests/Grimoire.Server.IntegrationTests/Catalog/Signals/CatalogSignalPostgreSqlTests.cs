using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Signals;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Pricing;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Catalog.Summaries.RecurringWorkSeed;

namespace Grimoire.Server.IntegrationTests.Catalog.Signals;

/// <summary>
/// Refresh signals (design Decision 9) against PostgreSQL: the baseline rules, the two
/// signals, the fail-closed paths, the bounds, and the atomic queue or reuse decision.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogSignalPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid BaselineId = Guid.Parse("10000000-0000-0000-0000-0000000000b1");
    private static readonly DateTime Now = new(2026, 6, 1, 12, 0, 0);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>Baseline "No comparable baseline exists": no completed snapshot.</summary>
    [Fact]
    public async Task NoCompletedSnapshotIsASkipWithNoJob()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(
            Import(Guid.NewGuid(), sourceKind: "seed") +
            Import(Guid.NewGuid(), status: "failed") +
            Import(Guid.NewGuid(), status: "skipped"));

        var row = await RunAsync(host);

        Assert.Equal(CatalogSignalDecisions.Skip, row.Decision);
        Assert.Equal(CatalogSignalEvaluator.NoBaselineReason, row.ReasonSummary);
        Assert.Empty(row.SignalKeys);
        Assert.Null(row.TargetSnapshotJobId);
        Assert.Null(row.SnapshotJobId);
        Assert.Equal(Now, row.EvaluatedAt);
        Assert.Equal(0, host.Scryfall.BulkFetches);
        await AssertNoSnapshotJobAsync(host);
    }

    /// <summary>Baseline "No comparable baseline exists": incomplete comparison metadata.</summary>
    [Theory]
    [InlineData("download_uri")]
    [InlineData("size")]
    [InlineData("source_updated_at")]
    public async Task ABaselineWithoutComparisonMetadataIsASkip(string missing)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(
            Import(BaselineId, downloadUri: missing == "download_uri" ? "  " : "https://x.example/a.json", size: missing == "size" ? null : 1000) +
            (missing == "source_updated_at" ? $"UPDATE public.catalog_imports SET source_updated_at = NULL WHERE id = '{BaselineId}';" : string.Empty));

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Skip, CatalogSignalEvaluator.IncompleteBaselineReason), (row.Decision, row.ReasonSummary));
        Assert.Equal(0, host.Scryfall.BulkFetches);
    }

    [Fact]
    public async Task NoQueueWorthyChangeIsASkipWithTheObservations()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId) + Set("TST") + Set("FUT", releasedAt: "2026-09-01"));
        host.Scryfall.SetsBody = FakeScryfallSource.SetsDocument(
            FakeScryfallSource.Set("tst"),
            FakeScryfallSource.Set("fut", releasedAt: "2026-09-01"));

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Skip, CatalogSignalEvaluator.NoChangeReason), (row.Decision, row.ReasonSummary));
        Assert.Equal(new DateTime(2026, 5, 31, 9, 0, 0), row.ObservedBulkUpdatedAt);
        Assert.Equal(1000, row.ObservedBulkSize);
        Assert.Equal(new DateTime(2026, 6, 1, 11, 59, 30), row.ObservedSetsUpdatedAt);
        Assert.Empty(row.ObservedSetCodes);
        await AssertNoSnapshotJobAsync(host);
    }

    /// <summary>Baseline "Bulk metadata or released-set state changes": bulk metadata.</summary>
    [Theory]
    [InlineData("https://data.scryfall.io/default-cards/default-cards-2.json", "2026-05-31T09:00:00Z", 1000L)]
    [InlineData("https://data.scryfall.io/default-cards/default-cards-1.json", "2026-05-31T09:00:01.5+00:00", 1000L)]
    [InlineData("https://data.scryfall.io/default-cards/default-cards-1.json", "2026-05-31T09:00:00Z", 1001L)]
    [InlineData("https://data.scryfall.io/default-cards/default-cards-1.json", "2026-05-31T09:00:00Z", 1000L, true)]
    public async Task ChangedBulkMetadataQueuesAPlainSnapshotJobAtomically(string uri, string updatedAt, long size, bool jsonLines = false)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk(
            jsonLines ? uri.Replace(".json", ".jsonl.gz", StringComparison.Ordinal) : uri, updatedAt, size, jsonLines);

        var row = await RunAsync(host);

        Assert.Equal(CatalogSignalDecisions.Queue, row.Decision);
        Assert.Equal([CatalogSignalEvaluator.BulkSignalKey], row.SignalKeys);
        Assert.Equal(CatalogSignalEvaluator.BulkChangeReason, row.ReasonSummary);
        var job = Assert.Single(await host.JobsAsync(CatalogJobKinds.RefreshKind));
        Assert.Equal(job.Id, row.TargetSnapshotJobId);
        Assert.Equal((JobStates.Available, "snapshot"), (job.State, job.UniqueKey));
        Assert.True(JsonElement.DeepEquals(
            JsonElement.Parse("""{"source_kind":"snapshot","force":false}"""),
            JsonElement.Parse(job.Args)));
        Assert.Single(host.Events(1583));
    }

    /// <summary>Baseline "Bulk metadata or released-set state changes": released sets, and the reason text.</summary>
    [Fact]
    public async Task ReleasedSetDeltasQueueWithUppercasedCodesAndABoundedReason()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(
            Import(BaselineId) +
            Set("AAA") +
            Set("BBB", setType: "core") +
            Set("CCC", releasedAt: "2025-12-31") +
            Set("PAAA", setType: "promo", parent: "AAA", root: "AAA", mainline: false));
        host.Scryfall.SetsBody = FakeScryfallSource.SetsDocument(
        [
            FakeScryfallSource.Set("aaa"),
            FakeScryfallSource.Set("bbb"),
            FakeScryfallSource.Set("ccc"),
            FakeScryfallSource.Set("paaa", setType: "promo", parent: "aaa"),
            .. Enumerable.Range(1, 6).Select(static n => FakeScryfallSource.Set($"n{n}x")),
            FakeScryfallSource.Set("zzz", releasedAt: "2026-06-02")
        ]);

        var row = await RunAsync(host);

        Assert.Equal(CatalogSignalDecisions.Queue, row.Decision);
        Assert.Equal([CatalogSignalEvaluator.SetsSignalKey], row.SignalKeys);
        Assert.Equal(["BBB", "CCC", "N1X", "N2X", "N3X", "N4X", "N5X", "N6X"], row.ObservedSetCodes);
        Assert.Equal("Released set metadata changed for BBB, CCC, N1X, N2X, N3X, and 3 more set codes.", row.ReasonSummary);
        Assert.NotNull(row.TargetSnapshotJobId);
    }

    [Fact]
    public async Task BothSignalsJoinTheirReasons()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk("https://data.scryfall.io/default-cards/default-cards-1.json", "2026-05-31T09:00:00Z", 2000);
        host.Scryfall.SetsBody = FakeScryfallSource.SetsDocument(FakeScryfallSource.Set("new"));

        var row = await RunAsync(host);

        Assert.Equal([CatalogSignalEvaluator.BulkSignalKey, CatalogSignalEvaluator.SetsSignalKey], row.SignalKeys);
        Assert.Equal(CatalogSignalEvaluator.BulkChangeReason + " Released set metadata changed for NEW.", row.ReasonSummary);
    }

    /// <summary>Baseline "Only unreleased sets differ", and malformed rows are ignored.</summary>
    [Fact]
    public async Task UnreleasedAndMalformedSetDifferencesDoNotQueue()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId) + Set("TST"));
        var blankType = FakeScryfallSource.Set("bad");
        blankType["set_type"] = " ";
        var noCode = FakeScryfallSource.Set("x");
        noCode.Remove("code");
        var blankParent = FakeScryfallSource.Set("bpr", parent: "");
        host.Scryfall.SetsBody = System.Text.Encoding.UTF8.GetBytes(
            "[" + string.Join(",", new[]
            {
                FakeScryfallSource.Set("tst").ToJsonString(),
                FakeScryfallSource.Set("fut", releasedAt: "2026-06-02").ToJsonString(),
                FakeScryfallSource.Set("und", releasedAt: null).ToJsonString(),
                FakeScryfallSource.Set("bdt", releasedAt: "June 1").ToJsonString(),
                blankType.ToJsonString(),
                noCode.ToJsonString(),
                blankParent.ToJsonString(),
                "null"
            }) + "]");

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Skip, CatalogSignalEvaluator.NoChangeReason), (row.Decision, row.ReasonSummary));
        await AssertNoSnapshotJobAsync(host);
    }

    /// <summary>
    /// Baseline "Existing snapshot work has custom arguments" and target "A queue decision meets
    /// incomplete snapshot work".
    /// </summary>
    [Fact]
    public async Task AQueueDecisionReusesIncompleteSnapshotWorkWithItsArgumentsUnchanged()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        var file = host.WriteCardFile("operator.json");
        var existing = await host.EnqueueAsync(
            CatalogJobKinds.RefreshKind,
            new CatalogRefreshJobArgs("snapshot", Force: true, FromFile: file),
            "snapshot");
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk("https://data.scryfall.io/default-cards/default-cards-9.json", "2026-05-31T09:00:00Z", 1000);

        var row = await RunAsync(host);

        Assert.Equal(CatalogSignalDecisions.Reuse, row.Decision);
        Assert.Equal(existing.Id, row.TargetSnapshotJobId);
        var job = Assert.Single(await host.JobsAsync(CatalogJobKinds.RefreshKind));
        Assert.Equal(existing.Args, job.Args);
        Assert.True(JsonElement.Parse(job.Args).GetProperty("force").GetBoolean());
    }

    /// <summary>Baseline "Upstream signal data is unavailable or malformed": bulk fetch.</summary>
    [Fact]
    public async Task BulkFetchFailureIsAFailedDecisionWithNoJob()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkFailure = new HttpRequestException(new string('x', 700));

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Failed, CatalogSignalEvaluator.BulkFetchFailedReason), (row.Decision, row.ReasonSummary));
        Assert.Equal(500, row.ErrorSummary!.Length);
        Assert.EndsWith("…", row.ErrorSummary, StringComparison.Ordinal);
        Assert.Null(row.TargetSnapshotJobId);
        Assert.Equal(0, host.Scryfall.SetsFetches);
        await AssertNoSnapshotJobAsync(host);
    }

    /// <summary>Baseline "Upstream signal data is unavailable or malformed": malformed bulk metadata.</summary>
    [Theory]
    [InlineData("https://x.example/a.json", "2026-05-31", null, "Missing required fields: updated_at, size")]
    [InlineData("", "2026-05-31T09:00:00Z", 1000L, "Missing required fields: download_uri")]
    [InlineData("https://x.example/a.json", "2026-05-31T09:00:00-00:00", 1000L, "Missing required fields: updated_at")]
    [InlineData("https://x.example/a.jsonl.gz", "2026-05-31T09:00:00Z", null, "Missing required fields: compressed_size", true)]
    [InlineData(null, "2026-05-31T09:00:00Z", 1000L, "Missing required fields: download_uri, size", true)]
    public async Task MalformedBulkMetadataIsAFailedDecision(string? uri, string? updatedAt, long? size, string error, bool jsonLines = false)
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk(uri, updatedAt, size, jsonLines);

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Failed, CatalogSignalEvaluator.BulkMalformedReason, error), (row.Decision, row.ReasonSummary, row.ErrorSummary));
        Assert.Null(row.ObservedBulkSize);
        await AssertNoSnapshotJobAsync(host);
    }

    [Fact]
    public async Task AFractionalSizeIsNotAnInteger()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkJson = """{"type":"default_cards","download_uri":"https://x.example/a.json","updated_at":"2026-05-31T09:00:00Z","size":1000.0}""";

        var row = await RunAsync(host);

        Assert.Equal("Missing required fields: size", row.ErrorSummary);
    }

    /// <summary>Baseline "Upstream signal data is unavailable or malformed": set metadata.</summary>
    [Fact]
    public async Task SetsFetchFailureIsAFailedDecisionKeepingTheBulkObservation()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.SetsFailure = new ScryfallSourceException("Scryfall /sets returned 500.");

        var row = await RunAsync(host);

        Assert.Equal(
            (CatalogSignalDecisions.Failed, CatalogSignalEvaluator.SetsFetchFailedReason, "Scryfall /sets returned 500."),
            (row.Decision, row.ReasonSummary, row.ErrorSummary));
        Assert.Equal((1000L, new DateTime(2026, 5, 31, 9, 0, 0)), (row.ObservedBulkSize!.Value, row.ObservedBulkUpdatedAt!.Value));
        Assert.Null(row.ObservedSetsUpdatedAt);
        await AssertNoSnapshotJobAsync(host);
    }

    [Fact]
    public async Task ANonObjectSetRowRaisesAndIsRecordedAsFailed()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.SetsBody = "[1]"u8.ToArray();

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Failed, CatalogSignalEvaluation.RaisedReason), (row.Decision, row.ReasonSummary));
        await AssertNoSnapshotJobAsync(host);
    }

    /// <summary>Target scenario "The signal evaluator raises".</summary>
    [Fact]
    public async Task ARaisingEvaluatorIsAFailedDecisionWithABoundedError()
    {
        var evaluator = new ScriptedEvaluator { Failure = new InvalidOperationException(new string('e', 640)) };
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture, services => services.AddSingleton<ICatalogSignalEvaluator>(evaluator));

        var row = await RunAsync(host);

        Assert.Equal((CatalogSignalDecisions.Failed, CatalogSignalEvaluation.RaisedReason), (row.Decision, row.ReasonSummary));
        Assert.Equal(new string('e', 499) + "…", row.ErrorSummary);
        Assert.Null(row.TargetSnapshotJobId);
        await AssertNoSnapshotJobAsync(host);
    }

    [Theory]
    [InlineData("reuse", "decision must be queue, skip, or failed")]
    [InlineData("blank-reason", "reason_summary must be a non-empty string")]
    [InlineData("null-key", "signal_keys must be a list of strings")]
    [InlineData("null-code", "observed_set_codes must be a list of strings")]
    [InlineData("no-time", "evaluated_at must be a DateTime")]
    public async Task AnInvalidEvaluatorResultIsAFailedDecisionThatEnqueuesNothing(string shape, string problem)
    {
        var at = new DateTimeOffset(Now, TimeSpan.Zero);
        var queue = new CatalogSignalEvaluation("queue", ["bulk_metadata_updated"], "Queue me.", null, null, null, null, [], at);
        var evaluator = new ScriptedEvaluator
        {
            Result = shape switch
            {
                "reuse" => queue with { Decision = "reuse" },
                "blank-reason" => queue with { ReasonSummary = " \n" },
                "null-key" => queue with { SignalKeys = ["bulk_metadata_updated", null] },
                "null-code" => queue with { ObservedSetCodes = [null] },
                _ => queue with { EvaluatedAt = null }
            }
        };
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture, services => services.AddSingleton<ICatalogSignalEvaluator>(evaluator));

        var row = await RunAsync(host);

        Assert.Equal(
            (CatalogSignalDecisions.Failed, CatalogSignalEvaluation.InvalidResultReason, problem),
            (row.Decision, row.ReasonSummary, row.ErrorSummary));
        await AssertNoSnapshotJobAsync(host);
    }

    [Fact]
    public async Task StoredEvaluationsAreBounded()
    {
        var at = new DateTimeOffset(2026, 6, 1, 12, 0, 0, 900, TimeSpan.Zero);
        var evaluator = new ScriptedEvaluator
        {
            Result = new CatalogSignalEvaluation(
                "skip",
                [.. Enumerable.Range(0, 10).Select(static n => $" key{9 - n} "), "key1", "  "],
                new string('r', 300),
                new string('x', 10),
                null,
                null,
                null,
                [.. Enumerable.Range(0, 70).Select(static n => $"s{n:D2}"), "s00", ""],
                at)
        };
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture, services => services.AddSingleton<ICatalogSignalEvaluator>(evaluator));

        var row = await RunAsync(host);

        Assert.Equal(["key0", "key1", "key2", "key3", "key4", "key5", "key6", "key7"], row.SignalKeys);
        Assert.Equal(64, row.ObservedSetCodes.Length);
        Assert.Equal("S00", row.ObservedSetCodes[0]);
        Assert.Equal("S63", row.ObservedSetCodes[^1]);
        Assert.Equal(new string('r', 279) + "…", row.ReasonSummary);
        Assert.Equal(Now, row.EvaluatedAt);
    }

    /// <summary>The job's completion commits with the evaluation; a lost attempt persists nothing.</summary>
    [Fact]
    public async Task HandlerCompletesFirstAndALostAttemptPersistsNothing()
    {
        await using var host = await RecurringWorkTestHost.CreateAsync(fixture);
        await host.SeedAsync(Import(BaselineId));
        host.Scryfall.BulkJson = FakeScryfallSource.Bulk("https://data.scryfall.io/default-cards/default-cards-3.json", "2026-05-31T09:00:00Z", 1000);
        var calls = 0;

        using (var scope = host.Services.CreateScope())
        {
            var handler = scope.ServiceProvider.GetRequiredService<CatalogSignalJobHandler>();
            await Assert.ThrowsAsync<JobAttemptLostException>(() => handler.HandleAsync(
                new JobExecution<CatalogSignalJobArgs>(41, CatalogJobKinds.SignalKind, 1, 5, new CatalogSignalJobArgs(), (transaction, _) =>
                {
                    calls++;
                    Assert.NotNull(transaction);
                    throw new JobAttemptLostException();
                }),
                Cancellation));
        }

        Assert.Equal(1, calls);
        Assert.Empty(await host.EvaluationsAsync());
        await AssertNoSnapshotJobAsync(host);

        using (var scope = host.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CatalogSignalJobHandler>().HandleAsync(
                CatalogPricingRefreshPostgreSqlTests.Execution(42, new CatalogSignalJobArgs()),
                Cancellation);
        }

        var row = Assert.Single(await host.EvaluationsAsync());
        Assert.Equal(CatalogSignalDecisions.Queue, row.Decision);
        Assert.Contains(host.Events(1583), static entry => entry.Message.Contains("jobId=42", StringComparison.Ordinal));
    }

    [Fact]
    public void DailyScheduleAndKindAreDeclared()
    {
        var schedule = CatalogJobKinds.DailySignalSchedule();
        Assert.Equal(("daily-signal", "0 0 0 * * ?", "catalog.signal", "{}", "global"), (schedule.Name, schedule.CronExpression, schedule.Kind, schedule.ArgsJson, schedule.UniqueKey));
    }

    private static async Task<CatalogRefreshSignalEvaluationRow> RunAsync(RecurringWorkTestHost host)
    {
        var returned = await host.Get<CatalogSignalRunner>().RunAsync(null, null, Cancellation);
        var stored = Assert.Single(await host.EvaluationsAsync());
        Assert.Equal(returned.Id, stored.Id);
        Assert.Equal(returned.Decision, stored.Decision);
        Assert.Equal(returned.TargetSnapshotJobId, stored.TargetSnapshotJobId);
        return stored;
    }

    private static async Task AssertNoSnapshotJobAsync(RecurringWorkTestHost host) =>
        Assert.Empty(await host.JobsAsync(CatalogJobKinds.RefreshKind));

    private sealed class ScriptedEvaluator : ICatalogSignalEvaluator
    {
        public CatalogSignalEvaluation? Result { get; init; }

        public Exception? Failure { get; init; }

        public Task<CatalogSignalEvaluation> EvaluateAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
            Failure is null ? Task.FromResult(Result!) : throw Failure;
    }
}
