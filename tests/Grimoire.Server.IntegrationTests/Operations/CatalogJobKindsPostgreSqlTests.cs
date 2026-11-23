using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The Operations runtime against the real Catalog job kinds: partitioned uniqueness of
/// <c>catalog.refresh</c>, <c>catalog.pricing_refresh</c>, and <c>catalog.signal</c>, and
/// the runner's argument-version check. Enqueues run on a web node, whose scheduler never
/// starts, so no Catalog handler runs unless a case starts a worker.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class CatalogJobKindsPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    /// <summary>
    /// "Fifty enqueues race in one partition": fifty parallel <c>catalog.refresh</c>
    /// enqueues of the snapshot source kind, with differing <c>force</c> and
    /// <c>from_file</c>, create one job; the other 49 return it with the conflict flag set,
    /// and its stored arguments are the winner's, unchanged.
    /// </summary>
    [Fact]
    public async Task FiftyRefreshEnqueuesInTheSnapshotPartitionCreateOneJobWithTheWinnersArguments()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var requests = Enumerable.Range(0, 50)
            .Select(static index => new CatalogRefreshJobArgs(
                CatalogAuditValues.SnapshotSourceKind,
                Force: index % 2 == 0,
                FromFile: index % 3 == 0 ? null : $"snapshot-{index}.json"))
            .ToList();
        Assert.Single(requests.Select(CatalogJobKinds.RefreshUniqueKey).Distinct());

        var results = await Task.WhenAll(requests.Select(args =>
            Task.Run(
                async () => (Args: args, Result: await web.EnqueueArgsAsync(
                    CatalogJobKinds.RefreshKind, args, CatalogJobKinds.RefreshUniqueKey(args), cancellationToken)),
                cancellationToken)));

        var winner = Assert.Single(results, static result => !result.Result.Conflict);
        Assert.Equal(49, results.Count(static result => result.Result.Conflict));
        var jobId = Assert.Single(results.Select(static result => result.Result.Job.Id).Distinct());
        Assert.Equal([jobId], await OperationsTestDatabase.JobIdsAsync(fixture, CatalogJobKinds.RefreshKind, cancellationToken));
        Assert.Equal([$"trigger:job-{jobId}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, jobId, cancellationToken));

        var stored = (await web.Services.GetRequiredService<IJobReader>().GetAsync(jobId, cancellationToken))!;
        Assert.Equal(winner.Args, ReadRefreshArgs(stored.Args));
        Assert.All(results, result => Assert.Equal(winner.Args, ReadRefreshArgs(result.Result.Job.Args)));
        output.WriteLine($"winner: {stored.Args}");
    }

    /// <summary>
    /// "A job arrives with an unknown argument version": a claimed <c>catalog.refresh</c> job
    /// stored with <c>args_version</c> 2 is cancelled with the version named in its errors,
    /// and no catalog import, pricing, or signal audit is created.
    /// </summary>
    [Fact]
    public async Task ARefreshJobWithAnUnknownArgumentVersionIsCancelledWithoutAnAudit()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var args = new CatalogRefreshJobArgs(CatalogAuditValues.SnapshotSourceKind, Force: true);
        var (job, conflict) = await web.EnqueueArgsAsync(
            CatalogJobKinds.RefreshKind, args, CatalogJobKinds.RefreshUniqueKey(args), cancellationToken);
        Assert.False(conflict);

        // The job and its first trigger as the enqueue committed them, then a version this build does not know.
        await OperationsTestDatabase.ExecuteAsync(
            fixture.TargetAdminConnectionString,
            "UPDATE grimoire_operations.jobs SET args_version = 2 WHERE id = @id",
            cancellationToken,
            ("id", job.Id));
        Assert.Equal([$"trigger:job-{job.Id}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

        await harness.StartWorkerAsync("worker-1", cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Cancelled, attempts: 1, effects: 0, cancellationToken);
        Assert.Equal(["unknown args_version 2"], row.Errors);
        Assert.Contains(harness.Logs.Entries, entry => entry.EventId.Id == 1606
            && entry.Properties.TryGetValue("jobId", out var id) && id is long value && value == job.Id);

        foreach (var table in new[] { "catalog_imports", "catalog_pricing_refreshes", "catalog_refresh_signal_evaluations" })
        {
            Assert.Equal(0, await OperationsTestDatabase.ScalarAsync<long>(fixture, $"SELECT count(*) FROM public.{table}", cancellationToken));
        }
    }

    /// <summary>
    /// "Work targets distinct partitions or queues": seed and snapshot refreshes, pricing
    /// refreshes for two different <c>from_file</c> inputs, and a signal evaluation, enqueued
    /// concurrently, each get their own job with no conflict, and all stay incomplete together
    /// across the three Catalog queues.
    /// </summary>
    [Fact]
    public async Task DistinctCatalogPartitionsAndQueuesEachGetTheirOwnJob()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var seed = new CatalogRefreshJobArgs(CatalogAuditValues.SeedSourceKind);
        var snapshot = new CatalogRefreshJobArgs(CatalogAuditValues.SnapshotSourceKind);
        var pricingA = new CatalogPricingRefreshJobArgs(FromFile: "pricing-a.json");
        var pricingB = new CatalogPricingRefreshJobArgs(FromFile: "pricing-b.json");
        Func<Task<(JobSummary Job, bool Conflict)>>[] enqueues =
        [
            () => web.EnqueueArgsAsync(CatalogJobKinds.RefreshKind, seed, CatalogJobKinds.RefreshUniqueKey(seed), cancellationToken),
            () => web.EnqueueArgsAsync(CatalogJobKinds.RefreshKind, snapshot, CatalogJobKinds.RefreshUniqueKey(snapshot), cancellationToken),
            () => web.EnqueueArgsAsync(CatalogJobKinds.PricingRefreshKind, pricingA, CatalogJobKinds.PricingRefreshUniqueKey(pricingA), cancellationToken),
            () => web.EnqueueArgsAsync(CatalogJobKinds.PricingRefreshKind, pricingB, CatalogJobKinds.PricingRefreshUniqueKey(pricingB), cancellationToken),
            () => web.EnqueueArgsAsync(CatalogJobKinds.SignalKind, new CatalogSignalJobArgs(), CatalogJobKinds.SignalUniqueKey, cancellationToken)
        ];

        var results = await Task.WhenAll(enqueues.Select(enqueue => Task.Run(enqueue, cancellationToken)));

        Assert.All(results, static result => Assert.False(result.Conflict));
        Assert.Equal(5, results.Select(static result => result.Job.Id).Distinct().Count());
        Assert.Equal(
            ["seed", "snapshot", "pricing-a.json", "pricing-b.json", CatalogJobKinds.SignalUniqueKey],
            results.Select(static result => result.Job.UniqueKey));
        Assert.Equal(
            [CatalogJobKinds.RefreshQueue, CatalogJobKinds.PricingRefreshQueue, CatalogJobKinds.SignalQueue],
            results.Select(static result => result.Job.Queue).Distinct());
        Assert.Equal(5, await OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            $"SELECT count(*) FROM grimoire_operations.jobs WHERE state NOT IN {OperationsTestDatabase.FinalStates}",
            cancellationToken));
        foreach (var (job, _) in results)
        {
            Assert.Equal(JobStates.Available, job.State);
            Assert.Equal([$"trigger:job-{job.Id}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));
        }
    }

    private static CatalogRefreshJobArgs ReadRefreshArgs(string json) =>
        System.Text.Json.JsonSerializer.Deserialize<CatalogRefreshJobArgs>(json, JobArgsJson.Options)!;
}
