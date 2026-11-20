using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The worker's start (design Decisions 5 and 6): a transient database error is retried with a
/// bounded backoff instead of stopping the worker at once, and the durable runner jobs are added
/// only when missing, never silently replaced.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class OperationsWorkerStartPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public async Task TransientDatabaseErrorsAtStartAreRetriedAndTheWorkerStarts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var failures = 2;
        var worker = await harness.StartWorkerAsync(
            "worker-1",
            cancellationToken,
            faults => faults.On(OperationsFaultPoint.BeforeWorkerStart, (_, _) =>
                Interlocked.Decrement(ref failures) >= 0
                    ? throw new TimeoutException("the database is not reachable yet")
                    : Task.CompletedTask));

        Assert.True(worker.Scheduler.IsStarted);
        Assert.Equal(2, harness.Logs.Entries.Count(static entry => entry.EventId.Id == 1619));
        Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);

        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "after-retry", "after-retry", cancellationToken);
        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
    }

    [Fact]
    public async Task ATransientErrorThatOutlastsTheRetriesStillStopsTheWorker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var worker = await harness.StartWorkerAsync(
            "worker-1",
            cancellationToken,
            static faults => faults.On(OperationsFaultPoint.BeforeWorkerStart, static (_, _) =>
                throw new TimeoutException("the database never comes back")),
            waitForStart: false);
        var service = worker.Services.GetServices<IHostedService>().OfType<OperationsWorkerService>().Single();

        await harness.PumpUntilAsync(() => Task.FromResult(service.ExecuteTask?.IsCompleted == true), cancellationToken);
        await Assert.ThrowsAsync<TimeoutException>(() => service.ExecuteTask!);
        Assert.False(worker.Scheduler.IsStarted);
        Assert.Equal(OperationsWorkerService.StartRetryDelays.Length, harness.Logs.Entries.Count(static entry => entry.EventId.Id == 1619));
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);
    }

    [Fact]
    public async Task ANonTransientErrorAtStartIsNotRetried()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var worker = await harness.StartWorkerAsync(
            "worker-1",
            cancellationToken,
            static faults => faults.On(OperationsFaultPoint.BeforeWorkerStart, static (_, _) =>
                throw new InvalidOperationException("misconfigured")),
            waitForStart: false);
        var service = worker.Services.GetServices<IHostedService>().OfType<OperationsWorkerService>().Single();

        await harness.PumpUntilAsync(() => Task.FromResult(service.ExecuteTask?.IsCompleted == true), cancellationToken);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteTask!);
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id is 1614 or 1619);
    }

    /// <summary>
    /// A stored durable runner job whose definition differs from this build's refuses the
    /// scheduler; it is neither replaced nor changed.
    /// </summary>
    [Fact]
    public async Task AStoredDurableJobIsNeverSilentlyReplaced()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var first = await harness.StartWebAsync("web-1", cancellationToken);
        await first.Scheduler.GetAsync(cancellationToken);
        const string Stored = """
            SELECT requests_recovery FROM grimoire_operations.qrtz_job_details
            WHERE sched_name = 'grimoire' AND job_group = 'queues' AND job_name = @queue
            """;
        Assert.True(await OperationsTestDatabase.ScalarAsync<bool>(fixture, Stored, cancellationToken, ("queue", OperationsTestKinds.Effect.Queue)));

        // A second build over the same, unchanged store keeps every stored job.
        var second = await harness.StartWebAsync("web-2", cancellationToken);
        await second.Scheduler.GetAsync(cancellationToken);

        await OperationsTestDatabase.ExecuteAsync(
            fixture.TargetAdminConnectionString,
            "UPDATE grimoire_operations.qrtz_job_details SET requests_recovery = false WHERE job_group = 'queues' AND job_name = @queue",
            cancellationToken,
            ("queue", OperationsTestKinds.Effect.Queue));
        var third = await harness.StartWebAsync("web-3", cancellationToken);
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(async () => await third.Scheduler.GetAsync(cancellationToken));
        Assert.Contains("is not replaced", refused.Message, StringComparison.Ordinal);
        Assert.False(await OperationsTestDatabase.ScalarAsync<bool>(fixture, Stored, cancellationToken, ("queue", OperationsTestKinds.Effect.Queue)));
    }
}
