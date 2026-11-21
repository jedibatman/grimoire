using System.Text.Json;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Decision 14's in-process failure injection, retries, schedules, administrator recovery,
/// and retention: cases 5, 8, 9, 10, 11, 15, 17, and 18.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class JobLifecyclePostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    /// <summary>Case 5: a timeout, then retries with backoff until discarded, each error recorded.</summary>
    [Fact]
    public async Task Case05TimeoutRetriesWithBackoffUntilDiscarded()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-5", "case-5", cancellationToken);

        var firstFailure = await harness.WaitForJobAsync(
            job.Id, static row => row.State == JobStates.Retryable, cancellationToken, TimeSpan.FromMinutes(1), TimeSpan.FromHours(2));
        var backoff = firstFailure.ScheduledAt - firstFailure.ErrorTimes[0];
        Assert.InRange(backoff, JobBackoff.Base(1), JobBackoff.Base(1) * (1 + JobBackoff.MaxJitter));
        await AssertOnlyAttemptTriggerAsync(job.Id, 2, cancellationToken);

        await harness.WaitForJobAsync(
            job.Id, static row => row.State == JobStates.Discarded, cancellationToken, TimeSpan.FromMinutes(1), TimeSpan.FromHours(4));
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Discarded, attempts: 3, effects: 0, cancellationToken);
        Assert.Equal(Enumerable.Repeat(QueuedJobRunner.TimedOutError, 3), row.Errors);
        Assert.Equal(3, harness.Script.CallsFor(job.Id));
    }

    /// <summary>
    /// Case 8: a schedule fire racing an operator enqueue reuses the partition, whichever
    /// comes first. The empty string is a real partition key (remote pricing's), not null.
    /// </summary>
    [Theory]
    [InlineData("global")]
    [InlineData("")]
    public async Task Case08ScheduleFireRacingAnOperatorEnqueueReusesThePartition(string partition)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(
            fixture, output, cancellationToken, new DateTimeOffset(2026, 11, 20, 12, 0, 10, TimeSpan.Zero));
        harness.ConfigureNodes = services => services.AddJobSchedule(JobSchedule.Create(
            "test-signal", "0 * * * * ?", OperationsTestKinds.Signal.Kind, new TestArgs("scheduled"), partition));
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Script.Before = (_, _) => gate.Task;
        try
        {
            var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
            var reader = worker.Services.GetRequiredService<IJobReader>();
            var web = await harness.StartWebAsync("web-1", cancellationToken);

            // The schedule fires first and its job is running; the operator reuses it.
            await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.Calls.Count == 1), cancellationToken);
            var scheduled = Assert.Single(await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));
            var reused = await web.EnqueueAsync(OperationsTestKinds.Signal, "operator", partition, cancellationToken);
            Assert.Equal(scheduled, reused.Id);
            Assert.Equal(JobStates.Executing, reused.State);

            // Two more schedule fires while it runs reuse it too.
            await harness.PumpForAsync(TimeSpan.FromMinutes(2), cancellationToken);
            Assert.Equal([scheduled], await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));
            Assert.True(harness.Logs.Entries.Count(static entry => entry.EventId.Id == 1601) >= 3);

            gate.TrySetResult();
            var first = await harness.AssertTerminalAsync(scheduled, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Equal("scheduled", Label((await reader.GetAsync(first.Id, cancellationToken))!));

            // The operator enqueues first, still pending; the next schedule fire reuses it.
            var future = harness.Time.GetUtcNow().AddMinutes(5);
            var queued = await web.EnqueueAsync(OperationsTestKinds.Signal, "operator-first", partition, cancellationToken, future);
            await harness.PumpForAsync(TimeSpan.FromMinutes(2), cancellationToken);
            var ids = await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken);
            Assert.Equal([scheduled, queued.Id], ids);
            await harness.AssertTerminalAsync(queued.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Equal("operator-first", Label((await reader.GetAsync(queued.Id, cancellationToken))!));
        }
        finally
        {
            gate.TrySetResult();
        }

        static string? Label(JobSummary job)
        {
            using var args = JsonDocument.Parse(job.Args);
            return args.RootElement.GetProperty("label").GetString();
        }
    }

    /// <summary>
    /// Case 9: a runtime stopped across three daily occurrences fires none of them on start
    /// (UTC cron, <c>DoNothing</c>), and the next occurrence is correct and fires once.
    /// </summary>
    [Fact]
    public async Task Case09StoppedAcrossThreeDailyOccurrencesFiresNoneAndTheNextIsCorrect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var start = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken, start);
        harness.ConfigureNodes = static services => services.AddJobSchedule(JobSchedule.Create(
            "test-daily", "0 0 0 * * ?", OperationsTestKinds.Signal.Kind, new TestArgs("daily"), "global"));
        var first = await harness.StartWorkerAsync("worker-a", cancellationToken);
        var registered = await (await first.Scheduler.GetAsync(cancellationToken)).GetTrigger(
            OperationsJobKeys.Schedule("test-daily"), cancellationToken);
        var cron = Assert.IsAssignableFrom<ICronTrigger>(registered);
        Assert.Equal(TimeZoneInfo.Utc.Id, cron.TimeZone.Id);
        Assert.Equal(CronTriggerMisfireInstruction.DoNothing, cron.MisfireInstruction);
        Assert.NotNull(await (await first.Scheduler.GetAsync(cancellationToken)).GetTrigger(
            OperationsJobKeys.Schedule(JobPruneHandler.ScheduleName), cancellationToken));
        await first.StopAsync();

        harness.Clock!.Advance(TimeSpan.FromDays(3));
        var second = await harness.StartWorkerAsync("worker-b", cancellationToken);
        await harness.PumpForAsync(TimeSpan.FromHours(1), cancellationToken, TimeSpan.FromMinutes(1));
        Assert.Empty(await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));
        var next = (await (await second.Scheduler.GetAsync(cancellationToken)).GetTrigger(
            OperationsJobKeys.Schedule("test-daily"), cancellationToken))!.NextFireTimeUtc;
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero), next);

        await harness.PumpUntilAsync(
            async () => (await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken)).Count > 0,
            cancellationToken,
            TimeSpan.FromMinutes(1),
            TimeSpan.FromHours(13));
        var jobId = Assert.Single(await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));
        var row = await harness.AssertTerminalAsync(jobId, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.InRange(row.ScheduledAt, next!.Value, next.Value.AddMinutes(1));
    }

    /// <summary>
    /// Case 10: retry and cancel races fail closed: concurrent actions change the job once,
    /// leave at most one trigger, and never produce a second effect.
    /// </summary>
    [Fact]
    public async Task Case10RetryAndCancelRacesFailClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (call, _) =>
            call.Attempt == 1 && call.Label.StartsWith("fail", StringComparison.Ordinal)
                ? throw new InvalidOperationException("first attempt fails")
                : Task.CompletedTask;
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        // Two retries of one discarded job: one succeeds, one finds it no longer eligible.
        var discarded = await worker.EnqueueAsync(OperationsTestKinds.Fragile, "fail-retry", "case-10-retry", cancellationToken);
        await harness.WaitForJobAsync(discarded.Id, static row => row.State == JobStates.Discarded, cancellationToken);
        var retries = await Task.WhenAll(
            Task.Run(() => web.Recovery.RetryAsync(discarded.Id, "cli", cancellationToken), cancellationToken),
            Task.Run(() => worker.Recovery.RetryAsync(discarded.Id, "cli", cancellationToken), cancellationToken));
        Assert.Equal(
            [JobRecoveryOutcome.Succeeded, JobRecoveryOutcome.Ineligible],
            retries.Select(static result => result.Outcome).Order());
        await AssertOnlyAttemptTriggerAsync(discarded.Id, 2, cancellationToken);
        var retried = await harness.AssertTerminalAsync(discarded.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal(2, retried.MaxAttempts);

        // Two cancels of one scheduled job: one succeeds and unschedules its trigger.
        var pending = await web.EnqueueAsync(
            OperationsTestKinds.Effect, "cancel", "case-10-cancel", cancellationToken, harness.Time.GetUtcNow().AddHours(1));
        var cancels = await Task.WhenAll(
            Task.Run(() => web.Recovery.CancelAsync(pending.Id, "cli", cancellationToken), cancellationToken),
            Task.Run(() => worker.Recovery.CancelAsync(pending.Id, "cli", cancellationToken), cancellationToken));
        Assert.Equal(
            [JobRecoveryOutcome.Succeeded, JobRecoveryOutcome.Ineligible],
            cancels.Select(static result => result.Outcome).Order());
        await harness.PumpForAsync(TimeSpan.FromHours(1).Add(TimeSpan.FromMinutes(1)), cancellationToken, TimeSpan.FromMinutes(1));
        await harness.AssertTerminalAsync(pending.Id, JobStates.Cancelled, attempts: 0, effects: 0, cancellationToken);

        // A retry racing a cancel on one discarded job: whichever order, one effect at most
        // and no orphaned trigger.
        var raced = await worker.EnqueueAsync(OperationsTestKinds.Fragile, "fail-race", "case-10-race", cancellationToken);
        await harness.WaitForJobAsync(raced.Id, static row => row.State == JobStates.Discarded, cancellationToken);
        await Task.WhenAll(
            Task.Run(() => web.Recovery.RetryAsync(raced.Id, "cli", cancellationToken), cancellationToken),
            Task.Run(() => worker.Recovery.CancelAsync(raced.Id, "cli", cancellationToken), cancellationToken));
        var settled = await harness.WaitForJobAsync(
            raced.Id, static row => row.State is JobStates.Completed or JobStates.Cancelled, cancellationToken);
        await harness.AssertTerminalAsync(
            raced.Id, settled.State, attempts: settled.State == JobStates.Completed ? 2 : 1, effects: settled.State == JobStates.Completed ? 1 : 0, cancellationToken);

        // Kinds outside the recoverable list, and missing jobs, answer as not found; a running job is ineligible.
        var standalone = await web.EnqueueAsync(
            OperationsTestKinds.Standalone, "other-kind", "case-10-other", cancellationToken, harness.Time.GetUtcNow().AddHours(1));
        Assert.Equal(JobRecoveryOutcome.NotFound, (await web.Recovery.CancelAsync(standalone.Id, "cli", cancellationToken)).Outcome);
        Assert.Equal(JobRecoveryOutcome.NotFound, (await web.Recovery.RetryAsync(long.MaxValue, "cli", cancellationToken)).Outcome);
        Assert.Equal(JobStates.Scheduled, (await OperationsTestDatabase.ReadJobAsync(fixture, standalone.Id, cancellationToken))!.State);
    }

    /// <summary>Case 11: the prune at seven days plus one second removes job rows and keeps their audits.</summary>
    [Fact]
    public async Task Case11PruneAtSevenDaysPlusOneSecondRemovesJobsAndKeepsAudits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var now = harness.Time.GetUtcNow();
        var expired = now - JobPruneHandler.Retention - TimeSpan.FromSeconds(1);
        var kept = now - JobPruneHandler.Retention + TimeSpan.FromMinutes(5);
        var old = new Dictionary<string, long>
        {
            ["completed"] = await InsertFinalJobAsync("completed", "completed_at", expired, cancellationToken),
            ["cancelled"] = await InsertFinalJobAsync("cancelled", "cancelled_at", expired, cancellationToken),
            ["discarded"] = await InsertFinalJobAsync("discarded", "discarded_at", expired, cancellationToken)
        };
        var recent = await InsertFinalJobAsync("completed", "completed_at", kept, cancellationToken);
        var running = await InsertFinalJobAsync("retryable", "attempted_at", expired, cancellationToken);
        foreach (var jobId in old.Values.Append(recent))
        {
            await OperationsTestDatabase.ExecuteAsync(
                fixture.TargetAdminConnectionString,
                "INSERT INTO ops_test.audits (job_id, label) VALUES (@id, 'audit')",
                cancellationToken,
                ("id", jobId));
        }

        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        await using var connection = new Npgsql.NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(cancellationToken);
        long pruneId;
        await using (var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
        {
            using var result = await worker.Enqueuer.EnqueueAsync(
                transaction,
                new JobRequest<JobPruneArgs>(JobPruneHandler.Kind, new JobPruneArgs(), JobPruneHandler.UniqueKey),
                cancellationToken);
            pruneId = result.Job.Id;
            await transaction.CommitAsync(cancellationToken);
        }

        var prune = await harness.WaitForJobAsync(pruneId, static row => row.State == JobStates.Completed, cancellationToken);
        Assert.Equal(1, prune.Attempt);
        foreach (var jobId in old.Values)
        {
            Assert.Null(await OperationsTestDatabase.ReadJobAsync(fixture, jobId, cancellationToken));
        }

        Assert.NotNull(await OperationsTestDatabase.ReadJobAsync(fixture, recent, cancellationToken));
        Assert.NotNull(await OperationsTestDatabase.ReadJobAsync(fixture, running, cancellationToken));
        Assert.Equal(4, await OperationsTestDatabase.ScalarAsync<long>(fixture, "SELECT count(*) FROM ops_test.audits", cancellationToken));
        Assert.Equal(3, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM ops_test.audits WHERE job_id IS NULL", cancellationToken));
        Assert.Contains(harness.Logs.Entries, static entry => entry.EventId.Id == 1609);
        await harness.PumpUntilAsync(
            async () => (await OperationsTestDatabase.AttemptTriggersAsync(fixture, pruneId, cancellationToken)).Count == 0,
            cancellationToken);
    }

    /// <summary>
    /// Case 15: a stuck <c>executing</c> signal row is rescued, so the next daily signal is not
    /// blocked by its partition.
    /// </summary>
    [Fact]
    public async Task Case15StuckSignalRowIsRescuedSoTheNextDailySignalRuns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(
            fixture, output, cancellationToken, new DateTimeOffset(2026, 11, 20, 23, 50, 0, TimeSpan.Zero));
        harness.ConfigureNodes = static services => services.AddJobSchedule(JobSchedule.Create(
            "test-daily-signal", "0 0 0 * * ?", OperationsTestKinds.Signal.Kind, new TestArgs("daily"), "global"));
        var stuck = await OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            """
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, unique_key, errors,
                 inserted_at, scheduled_at, attempted_at, attempted_by, fire_instance_id)
            VALUES ('test.signal', 'test_signal', '{"label":"stuck"}', 1, 'executing', 1, 3, 'global', '[]',
                    @at, @at, @at, 'worker-gone', 'fired-entry-gone')
            RETURNING id
            """,
            cancellationToken,
            ("at", harness.Time.GetUtcNow().AddMinutes(-10)));

        await harness.StartWorkerAsync("worker-1", cancellationToken);
        var rescued = await harness.AssertTerminalAsync(stuck, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([JobRows.StoppedAttempt(1)], rescued.Errors);

        await harness.PumpUntilAsync(
            async () => (await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken)).Count == 2,
            cancellationToken,
            TimeSpan.FromSeconds(10));
        var next = (await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken))[1];
        var row = await harness.AssertTerminalAsync(next, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal(new DateTimeOffset(2026, 11, 21, 0, 0, 0, TimeSpan.Zero), row.ScheduledAt.AddTicks(-(row.ScheduledAt.Ticks % TimeSpan.TicksPerMinute)));
    }

    /// <summary>
    /// Case 17: retrying a <c>retryable</c> job with a pending backoff trigger replaces that
    /// trigger, and the job runs once.
    /// </summary>
    [Fact]
    public async Task Case17RetryReplacesThePendingBackoffTriggerAndRunsOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (call, _) =>
            call.Attempt == 1 ? throw new InvalidOperationException("first attempt fails") : Task.CompletedTask;
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-17", "case-17", cancellationToken);
        var failed = await harness.WaitForJobAsync(job.Id, static row => row.State == JobStates.Retryable, cancellationToken);
        await AssertOnlyAttemptTriggerAsync(job.Id, 2, cancellationToken);
        Assert.True(failed.ScheduledAt > harness.Time.GetUtcNow());

        var retried = await worker.Recovery.RetryAsync(job.Id, "cli", cancellationToken);
        Assert.Equal(JobRecoveryOutcome.Succeeded, retried.Outcome);
        Assert.Equal(JobStates.Available, retried.Job!.State);
        Assert.Equal([$"trigger:job-{job.Id}-2"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        await harness.PumpForAsync(TimeSpan.FromMinutes(2), cancellationToken);
        Assert.Single(harness.Script.Calls, call => call.JobId == job.Id && call.Attempt == 2);
        Assert.Equal(2, harness.Script.CallsFor(job.Id));
    }

    /// <summary>
    /// Case 18: a stale scan that discards a still-running attempt (one whose cancellation did
    /// not take effect) makes that attempt's guarded final write roll back its business transaction.
    /// </summary>
    [Fact]
    public async Task Case18StaleScanMakesTheRunningAttemptsFinalWriteRollBack()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Script.Before = (_, _) => gate.Task;
        harness.Script.IgnoreCancellation = true;
        try
        {
            var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
            var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-18", "case-18", cancellationToken);
            await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(job.Id) == 1), cancellationToken);
            await harness.PumpForAsync(TimeSpan.FromHours(2).Add(TimeSpan.FromMinutes(1)), cancellationToken, TimeSpan.FromMinutes(1));
            Assert.Equal(JobStates.Executing, (await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken))!.State);

            var stale = await worker.Recovery.DiscardStaleAsync(TimeSpan.FromHours(2), cancellationToken);
            Assert.Equal([job.Id], stale.Select(static summary => summary.Id));

            gate.TrySetResult();
            await harness.PumpUntilAsync(
                () => Task.FromResult(harness.Logs.Entries.Any(static entry => entry.EventId.Id == 1613)),
                cancellationToken);
            var row = await harness.AssertTerminalAsync(job.Id, JobStates.Discarded, attempts: 1, effects: 0, cancellationToken);
            Assert.Equal([JobRecovery.StaleError], row.Errors);
            Assert.Equal([job.Id], harness.Script.LostCompletions);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    /// <summary>
    /// The job has exactly one trigger, for <paramref name="attempt"/>, once the previous fire's
    /// entry is cleared (Quartz removes it just after the runner returns). It may already be
    /// firing, so a fired entry of the same name also counts.
    /// </summary>
    private async Task AssertOnlyAttemptTriggerAsync(long jobId, int attempt, CancellationToken cancellationToken)
    {
        var expected = $"job-{jobId}-{attempt}";
        IReadOnlyList<string> names = [];
        for (var round = 0; round < 50; round++)
        {
            names = await OperationsTestDatabase.AttemptTriggersAsync(fixture, jobId, cancellationToken);
            if (names.All(name => name.EndsWith(":" + expected, StringComparison.Ordinal)))
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }

        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.EndsWith(":" + expected, name, StringComparison.Ordinal));
        Assert.True(names.Count(static name => name.StartsWith("trigger:", StringComparison.Ordinal)) <= 1);
    }

    private Task<long> InsertFinalJobAsync(string state, string column, DateTimeOffset at, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            $"""
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, unique_key, errors,
                 inserted_at, scheduled_at, {column})
            VALUES ('test.effect', 'test', @args::jsonb, 1, @state, 1, 3, @key, '[]', @at, @at, @at)
            RETURNING id
            """,
            cancellationToken,
            ("args", """{"label":"old"}"""),
            ("state", state),
            ("key", $"prune-{state}-{at.Ticks}"),
            ("at", at));
}
