using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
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

        // The start event follows the scheduler's start on the worker's own thread.
        await harness.PumpUntilAsync(
            () => Task.FromResult(harness.Logs.Entries.Any(static entry => entry.EventId.Id == 1614)),
            cancellationToken);
        Assert.Equal(2, harness.Logs.Entries.Count(static entry => entry.EventId.Id == 1619));
        Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);

        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "after-retry", "after-retry", cancellationToken);
        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
    }

    /// <summary>
    /// "Start the worker before the readiness gate opens": a worker started on an empty
    /// database, and still closed after <c>migrate</c> until its next readiness pass, registers
    /// no schedule, starts no scheduler, and claims no job; once the pass opens the gate, the
    /// same host starts its scheduler, registers its schedules, and runs the waiting job.
    /// </summary>
    [Fact]
    public async Task AWorkerStartedBeforeTheReadinessGateOpensWaitsAndThenProceedsWithoutARestart()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken, migrate: false);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken, waitForStart: false, requireOpen: false);
        var gate = worker.Services.GetRequiredService<ITargetReadinessGate>();
        var monitor = worker.Services.GetRequiredService<TargetReadinessMonitor>();

        // Pending on the empty database, across several readiness passes.
        await harness.PumpForAsync(TimeSpan.FromSeconds(30), cancellationToken);
        Assert.False(gate.IsOpen);
        Assert.Equal(TargetReadinessState.Pending, monitor.Current.State);
        Assert.Equal(TargetDatabaseGuard.MarkerMissingPendingReason, monitor.Current.Reason);
        Assert.False(worker.Scheduler.IsStarted);
        Assert.Null(worker.Scheduler.InstanceId);
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);

        // Migrated, with a job and its trigger waiting; the fake clock stands still, so the
        // worker's next readiness pass is not yet due and its gate stays closed.
        await harness.MigrateAsync(cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "before-gate", "before-gate", cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        Assert.False(gate.IsOpen);
        Assert.Equal(0, await ScheduleTriggerCountAsync(cancellationToken));
        Assert.False(worker.Scheduler.IsStarted);
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);
        var waiting = (await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken))!;
        Assert.Equal((JobStates.Available, 0), (waiting.State, waiting.Attempt));
        Assert.Equal(0, harness.Script.CallsFor(job.Id));
        Assert.Equal([$"trigger:job-{job.Id}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

        // The next pass opens the gate in the same host: no restart.
        await harness.PumpUntilAsync(
            () => Task.FromResult(worker.Scheduler.IsStarted && harness.Logs.Entries.Any(static entry => entry.EventId.Id == 1614)),
            cancellationToken);
        Assert.True(gate.IsOpen);
        var started = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1614);
        Assert.Equal(
            ["schedule-daily-pricing", "schedule-daily-prune", "schedule-daily-signal", "schedule-weekly-snapshot"],
            await ScheduleTriggerNamesAsync(cancellationToken));
        Assert.Equal(4, Convert.ToInt32(started.Properties["schedules"], System.Globalization.CultureInfo.InvariantCulture));
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal("worker-1", row.AttemptedBy);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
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

    private Task<long> ScheduleTriggerCountAsync(CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE sched_name = 'grimoire' AND trigger_group = 'schedules'",
            cancellationToken);

    private async Task<IReadOnlyList<string>> ScheduleTriggerNamesAsync(CancellationToken cancellationToken)
    {
        await using var connection = new Npgsql.NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(
            """
            SELECT trigger_name FROM grimoire_operations.qrtz_triggers
            WHERE sched_name = 'grimoire' AND trigger_group = 'schedules' ORDER BY trigger_name
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var names = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}
