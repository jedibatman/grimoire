using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// In-process failure injection, stops and recovery: cases 3, 4, 12, 13, 14,
/// 16, 19, and 20, plus the reconciler's errored-trigger, paging, lapsed check-in, and
/// unregistered recovering-fire rules, and the check-in wait case 19 relies on. "Either
/// recovery path" is proven path by path: Quartz recovery (a recovering fire applies the
/// single recovery rule) and the reconciler's stuck-attempt rescue after its five-minute
/// grace period.
/// </summary>
[Collection(OperationsPostgreSqlTestGroup.Name)]
public sealed class JobRecoveryPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    public const string QuartzRecovery = "quartz_recovery";
    public const string ReconcilerRescue = "reconciler_rescue";

    private static readonly string StoppedAttemptOne = JobRows.StoppedAttempt(1);

    /// <summary>
    /// Case 3: a stop (a process death) after claim. Recovery by either path records the
    /// stopped attempt exactly once, and the job runs once more.
    /// </summary>
    [Theory]
    [InlineData(QuartzRecovery)]
    [InlineData(ReconcilerRescue)]
    public async Task Case03StopAfterClaimIsRecoveredOnceAndRunsOnceMore(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var dying = await harness.StartWorkerAsync("worker-a", cancellationToken);
        dying.Faults.HoldUntilCrash(OperationsFaultPoint.AfterClaim);
        var job = await dying.EnqueueAsync(OperationsTestKinds.Effect, "case-3", "case-3", cancellationToken);
        await harness.PumpUntilAsync(() => Task.FromResult(dying.Faults.Reached.Task.IsCompleted), cancellationToken);
        var claimed = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1, "worker-a"), (claimed!.State, claimed.Attempt, claimed.AttemptedBy));

        await dying.CrashAsync();
        if (path == ReconcilerRescue)
        {
            await MimicLostQuartzRecoveryAsync("worker-a", cancellationToken);
        }

        await harness.StartWorkerAsync("worker-b", cancellationToken);
        if (path == ReconcilerRescue)
        {
            await AssertNotRescuedWithinGraceAsync(harness, job.Id, cancellationToken);
        }

        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal("worker-b", row.AttemptedBy);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
        AssertStoppedAttemptSource(harness, path == QuartzRecovery ? "recovering_fire" : "reconciler");
    }

    /// <summary>
    /// Case 4: a stop after the handler's business commit (which completed the job). The
    /// recovering re-fire finds the final state and exits; the effect count stays 1.
    /// </summary>
    [Fact]
    public async Task Case04StopAfterBusinessCommitRefiresAsADuplicate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Script.AfterCommit = async (call, _) =>
        {
            if (call.Node == "worker-a")
            {
                reached.TrySetResult();
                await held.Task;
            }
        };
        try
        {
            var dying = await harness.StartWorkerAsync("worker-a", cancellationToken);
            var job = await dying.EnqueueAsync(OperationsTestKinds.Effect, "case-4", "case-4", cancellationToken);
            await harness.PumpUntilAsync(() => Task.FromResult(reached.Task.IsCompleted), cancellationToken);
            Assert.Equal(JobStates.Completed, (await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken))!.State);
            Assert.Equal(1, await OperationsTestDatabase.ScalarAsync<long>(
                fixture,
                "SELECT count(*) FROM grimoire_operations.qrtz_fired_triggers WHERE instance_name = 'worker-a'",
                cancellationToken));

            await dying.CrashAsync();
            await harness.StartWorkerAsync("worker-b", cancellationToken);
            await harness.PumpUntilAsync(
                () => Task.FromResult(harness.Logs.Entries.Any(static entry =>
                    entry.EventId.Id == 1611 && entry.SearchableText.Contains("final_state", StringComparison.Ordinal))),
                cancellationToken);

            var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Empty(row.Errors);
            Assert.Equal(1, harness.Script.CallsFor(job.Id));
        }
        finally
        {
            held.TrySetResult();
        }
    }

    /// <summary>Case 12: a deleted trigger for an available job is recreated by the reconciler and runs once.</summary>
    [Fact]
    public async Task Case12DeletedTriggerIsRecreatedByTheReconcilerAndRunsOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "case-12", "case-12", cancellationToken);
        await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
        Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

        await harness.StartWorkerAsync("worker-1", cancellationToken);
        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
    }

    /// <summary>
    /// Case 13: a graceful stop mid-attempt interrupts it without a write; after the next start
    /// either recovery path records the stopped attempt exactly once and the job runs once more.
    /// </summary>
    [Theory]
    [InlineData(QuartzRecovery)]
    [InlineData(ReconcilerRescue)]
    public async Task Case13GracefulStopMidAttemptIsRecoveredOnceAfterTheNextStart(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (call, token) =>
            call.Attempt == 1 ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask;
        var stopping = await harness.StartWorkerAsync("worker-a", cancellationToken);
        var job = await stopping.EnqueueAsync(OperationsTestKinds.Effect, "case-13", "case-13", cancellationToken);
        await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(job.Id) == 1), cancellationToken);

        await stopping.StopAsync();
        var stopped = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (stopped!.State, stopped.Attempt));
        Assert.Empty(stopped.Errors);
        Assert.Equal(1, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));
        Assert.Contains(harness.Logs.Entries, static entry => entry.EventId.Id == 1612);

        if (path == ReconcilerRescue)
        {
            await OperationsTestDatabase.ExecuteAsync(
                fixture.AdminConnectionString,
                "DELETE FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'RECOVERING_JOBS'",
                cancellationToken);
        }

        await harness.StartWorkerAsync("worker-b", cancellationToken);
        if (path == ReconcilerRescue)
        {
            await AssertNotRescuedWithinGraceAsync(harness, job.Id, cancellationToken);
        }

        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal(2, harness.Script.CallsFor(job.Id));
        AssertStoppedAttemptSource(harness, path == QuartzRecovery ? "recovering_fire" : "reconciler");
    }

    /// <summary>
    /// Case 14: a connection drop after claim (every standalone final write fails as transient)
    /// leaves the row <c>executing</c>; the reconciler rescues it only after the grace period.
    /// </summary>
    [Fact]
    public async Task Case14ConnectionDropAfterClaimIsRescuedAfterTheGracePeriod()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (call, _) =>
            call.Attempt == 1 ? throw new InvalidOperationException("handler failed") : Task.CompletedTask;
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        worker.Faults.On(OperationsFaultPoint.BeforeStandaloneFinalWrite, static (_, _) => throw new TimeoutException("connection dropped"));
        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-14", "case-14", cancellationToken);

        await harness.PumpUntilAsync(
            () => Task.FromResult(harness.Logs.Entries.Any(static entry => entry.EventId.Id == 1615)),
            cancellationToken,
            TimeSpan.FromMilliseconds(250));
        worker.Faults.Clear(OperationsFaultPoint.BeforeStandaloneFinalWrite);
        var dropped = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (dropped!.State, dropped.Attempt));
        Assert.Empty(dropped.Errors);

        await AssertNotRescuedWithinGraceAsync(harness, job.Id, cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        AssertStoppedAttemptSource(harness, "reconciler");
    }

    /// <summary>
    /// Case 16: the reconciler sees a pending Quartz recovery trigger for an available job and
    /// creates no second trigger; the recovery trigger then runs the job once.
    /// </summary>
    [Fact]
    public async Task Case16PendingRecoveryTriggerKeepsTheReconcilerFromAddingASecond()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "case-16", "case-16", cancellationToken);
        await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
        await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow().AddHours(1), cancellationToken);

        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        await worker.Reconciler.ReconcileAsync(cancellationToken);
        await harness.PumpForAsync(TimeSpan.FromMinutes(3), cancellationToken, TimeSpan.FromSeconds(5));
        Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));
        Assert.Equal(1, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);

        await harness.PumpForAsync(TimeSpan.FromHours(1), cancellationToken, TimeSpan.FromSeconds(30));
        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
    }

    /// <summary>
    /// A recovering fire held after Quartz.NET wrote its fired entry and before the runner
    /// registered it: the job is still available, its recovery trigger can no longer fire, and its
    /// only fired entry is this worker's own. The worker's lost-trigger pass counts that fire as
    /// pending and creates no second trigger; released, the recovering fire runs the job once.
    /// </summary>
    [Fact]
    public async Task RecoveringFireBeforeItRegistersKeepsTheReconcilerFromAddingASecond()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var web = await harness.StartWebAsync("web-1", cancellationToken);
            var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "registration-gap", "registration-gap", cancellationToken);
            await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
            await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow(), cancellationToken);

            var worker = await harness.StartWorkerAsync(
                "worker-1",
                cancellationToken,
                faults => faults.On(OperationsFaultPoint.BeforeFireRegistered, async (jobId, _) =>
                {
                    if (jobId == job.Id)
                    {
                        reached.TrySetResult();
                        await gate.Task;
                    }
                }));
            await harness.PumpUntilAsync(() => Task.FromResult(reached.Task.IsCompleted), cancellationToken);

            var held = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
            Assert.Equal((JobStates.Available, 0), (held!.State, held.Attempt));
            Assert.Equal("worker-1", await OperationsTestDatabase.ScalarAsync<string>(
                fixture,
                "SELECT instance_name FROM grimoire_operations.qrtz_fired_triggers WHERE trigger_group = 'RECOVERING_JOBS' AND trigger_name = @name",
                cancellationToken,
                ("name", $"recover_test_{job.Id}")));
            Assert.Equal(0, await FireableTriggersAsync(job.Id, cancellationToken));
            Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

            await worker.Reconciler.ReconcileAsync(cancellationToken);
            await harness.PumpForAsync(TimeSpan.FromMinutes(3), cancellationToken, TimeSpan.FromSeconds(5));
            Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));
            Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);

            gate.TrySetResult();
            await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Equal(1, harness.Script.CallsFor(job.Id));
            Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    /// <summary>
    /// Case 19: a recovering fire that claims the job and runs longer than five minutes keeps
    /// its live fired entry, so the reconciler does not rescue it.
    /// </summary>
    [Fact]
    public async Task Case19LongRunningRecoveringFireIsNotRescued()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Script.Before = (_, _) => gate.Task;
        try
        {
            var web = await harness.StartWebAsync("web-1", cancellationToken);
            var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "case-19", "case-19", cancellationToken);
            await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
            await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow(), cancellationToken);

            await harness.StartWorkerAsync("worker-1", cancellationToken);
            await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(job.Id) == 1), cancellationToken);
            Assert.Contains(harness.Logs.Entries, static entry =>
                entry.EventId.Id == 1602 && entry.SearchableText.Contains("claimed_recovering", StringComparison.Ordinal));

            await harness.PumpForAsync(TimeSpan.FromMinutes(10), cancellationToken, TimeSpan.FromSeconds(5));
            var running = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
            Assert.Equal((JobStates.Executing, 1), (running!.State, running.Attempt));
            Assert.Empty(running.Errors);
            Assert.Equal("RECOVERING_JOBS", await OperationsTestDatabase.ScalarAsync<string>(
                fixture,
                "SELECT trigger_group FROM grimoire_operations.qrtz_fired_triggers WHERE entry_id = @entry",
                cancellationToken,
                ("entry", running.FireInstanceId!)));
            Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1607);

            gate.TrySetResult();
            var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Empty(row.Errors);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    /// <summary>
    /// Case 19, by the database rule rather than the reconciler's own in-memory fires: an
    /// attempt running on another, checked-in instance keeps its live fired entry, so a
    /// reconciler that does not run it leaves it alone for longer than the grace period. The
    /// attempt is claimed either by an ordinary attempt trigger or by a recovering fire; either
    /// way no trigger that can still fire remains, so only fired-entry liveness keeps it.
    /// </summary>
    [Theory]
    [InlineData("ordinary")]
    [InlineData("recovering")]
    public async Task Case19AttemptOnAnotherCheckedInInstanceIsNotRescued(string claim)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var clock = harness.Clock!;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Script.Before = (_, _) => gate.Task;
        try
        {
            var web = await harness.StartWebAsync("web-1", cancellationToken);
            var job = await web.EnqueueAsync(OperationsTestKinds.Effect, $"case-19-{claim}", $"case-19-{claim}", cancellationToken);
            if (claim == "recovering")
            {
                await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
                await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow(), cancellationToken);
            }

            await harness.StartWorkerAsync("worker-a", cancellationToken);
            await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(job.Id) == 1), cancellationToken);
            Assert.Contains(harness.Logs.Entries, entry =>
                entry.EventId.Id == 1602
                && entry.SearchableText.Contains(claim == "recovering" ? "claimed_recovering" : "outcome=claimed ", StringComparison.Ordinal));
            var claimed = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
            Assert.Equal("worker-a", await FireHolderAsync(claimed!.FireInstanceId!, cancellationToken));

            // The observer is web-1: the fire is not in its in-memory set, and no trigger that can
            // still fire names the job, so only worker-a's fired entry and check-in keep it live.
            var observer = web.CreateReconciler();
            for (var minute = 0; minute <= 6; minute++)
            {
                await WaitForFreshCheckinAsync(harness, "worker-a", cancellationToken);
                Assert.Equal(0, await FireableTriggersAsync(job.Id, cancellationToken));
                await observer.ReconcileAsync(cancellationToken);
                clock.Advance(TimeSpan.FromMinutes(1));
            }

            var running = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
            Assert.Equal((JobStates.Executing, 1, claimed.FireInstanceId), (running!.State, running.Attempt, running.FireInstanceId));
            Assert.Empty(running.Errors);
            Assert.Equal("worker-a", await FireHolderAsync(running.FireInstanceId!, cancellationToken));
            Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id == 1607);

            gate.TrySetResult();
            var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Empty(row.Errors);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    /// <summary>
    /// The check-in wait that <see cref="Case19AttemptOnAnotherCheckedInInstanceIsNotRescued"/>
    /// uses holds when the clock moves on while a check-in is still being written. Quartz reads
    /// the clock before it writes, so that check-in lands stale, and the loop's next sleep is a
    /// short pause on the fake clock, which nothing else advances. A row lock holds a check-in at
    /// exactly that point.
    /// </summary>
    [Fact]
    public async Task CheckinWaitHoldsWhenTheClockMovesDuringACheckin()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var clock = harness.Clock!;
        await harness.StartWorkerAsync("worker-a", cancellationToken);
        await WaitForFreshCheckinAsync(harness, "worker-a", cancellationToken);

        DateTimeOffset beforeJump;
        long beforeLock;
        await using (var holder = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await holder.OpenAsync(cancellationToken);
            await using var hold = await holder.BeginTransactionAsync(cancellationToken);
            int holderPid;
            await using (var lockRow = new NpgsqlCommand(
                """
                SELECT pg_backend_pid(), last_checkin_time FROM grimoire_operations.qrtz_scheduler_state
                WHERE instance_name = 'worker-a' FOR UPDATE
                """,
                holder,
                hold))
            await using (var reader = await lockRow.ExecuteReaderAsync(cancellationToken))
            {
                Assert.True(await reader.ReadAsync(cancellationToken));
                holderPid = reader.GetInt32(0);
                beforeLock = reader.GetInt64(1);
            }

            // The loop wakes, reads the clock, and blocks on its write behind the lock. A check-in
            // already in flight when the lock was taken blocks the same way, with an earlier time.
            clock.Advance(TimeSpan.FromSeconds(1));
            beforeJump = clock.GetUtcNow();
            await OperationsHarness.WaitWithoutAdvancingAsync(
                async () => await OperationsTestDatabase.ScalarAsync<long>(
                    fixture,
                    """
                    SELECT count(*) FROM pg_stat_activity
                    WHERE datname = current_database() AND @holder = ANY(pg_blocking_pids(pid))
                    """,
                    cancellationToken,
                    ("holder", holderPid)) > 0,
                cancellationToken);
            clock.Advance(TimeSpan.FromMinutes(1));
            await hold.RollbackAsync(cancellationToken);
        }

        // Only the blocked check-in writes the row next, and it lands stale against the jump:
        // the race's window.
        long landed = beforeLock;
        await OperationsHarness.WaitWithoutAdvancingAsync(
            async () => (landed = await LastCheckinAsync(harness, "worker-a", cancellationToken)) != beforeLock,
            cancellationToken);
        Assert.True(landed <= beforeJump.UtcTicks, "The blocked check-in read the clock after the jump.");
        await WaitForFreshCheckinAsync(harness, "worker-a", cancellationToken);
    }

    /// <summary>
    /// A recovering fire that claimed the job and whose process then died leaves its recovery
    /// trigger stored as executing or complete, its fired entry, and a lapsed check-in. That
    /// trigger can no longer fire, so it does not defer the rescue: the stopped attempt is
    /// recorded after the grace period and not before, and the retry runs once.
    /// </summary>
    [Fact]
    public async Task DeadRecoveringFireIsRescuedAfterGraceDespiteItsLeftoverRecoveryTrigger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var job = await web.EnqueueAsync(OperationsTestKinds.Effect, "dead-recovering", "dead-recovering", cancellationToken);
        await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
        await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow(), cancellationToken);

        var dying = await harness.StartWorkerAsync(
            "worker-a",
            cancellationToken,
            static faults => faults.HoldUntilCrash(OperationsFaultPoint.AfterClaim));
        await harness.PumpUntilAsync(() => Task.FromResult(dying.Faults.Reached.Task.IsCompleted), cancellationToken);
        Assert.Contains(harness.Logs.Entries, static entry =>
            entry.EventId.Id == 1602 && entry.SearchableText.Contains("claimed_recovering", StringComparison.Ordinal));
        await dying.CrashAsync();

        var claimed = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1, "worker-a"), (claimed!.State, claimed.Attempt, claimed.AttemptedBy));
        Assert.Equal("worker-a", await FireHolderAsync(claimed.FireInstanceId!, cancellationToken));
        var leftover = await OperationsTestDatabase.ScalarAsync<string>(
            fixture,
            "SELECT trigger_state FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'RECOVERING_JOBS' AND trigger_name = @name",
            cancellationToken,
            ("name", $"recover_test_{job.Id}"));
        Assert.Contains(leftover, (string[])["EXECUTING", "COMPLETE"]);

        var observer = web.CreateReconciler();
        await harness.PumpForAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await observer.ReconcileAsync(cancellationToken);
        await harness.PumpForAsync(JobReconciler.StuckGrace - TimeSpan.FromMinutes(1), cancellationToken, TimeSpan.FromSeconds(5));
        await observer.ReconcileAsync(cancellationToken);
        var waiting = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (waiting!.State, waiting.Attempt));
        Assert.Empty(waiting.Errors);

        await harness.PumpForAsync(TimeSpan.FromMinutes(1), cancellationToken, TimeSpan.FromSeconds(5));
        await observer.ReconcileAsync(cancellationToken);
        var rescued = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Retryable, 1), (rescued!.State, rescued.Attempt));
        Assert.Equal([StoppedAttemptOne], rescued.Errors);
        AssertStoppedAttemptSource(harness, "reconciler");

        await harness.StartWorkerAsync("worker-b", cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
        AssertStoppedAttemptSource(harness, "reconciler");
    }

    /// <summary>
    /// Case 19's converse: a fired entry whose instance's check-in in <c>qrtz_scheduler_state</c>
    /// has lapsed, with no recovery trigger, is rescued after the grace period and not before.
    /// The rescue records the stopped attempt once; a worker then runs the retry once, and its
    /// own cluster recovery of the dead instance finds the attempt already recorded.
    /// </summary>
    [Fact]
    public async Task Case19FiredEntryOfALapsedInstanceWithoutRecoveryIsRescuedAfterGrace()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var dying = await harness.StartWorkerAsync("worker-a", cancellationToken);
        dying.Faults.HoldUntilCrash(OperationsFaultPoint.AfterClaim);
        var job = await dying.EnqueueAsync(OperationsTestKinds.Effect, "case-19-lapsed", "case-19-lapsed", cancellationToken);
        await harness.PumpUntilAsync(() => Task.FromResult(dying.Faults.Reached.Task.IsCompleted), cancellationToken);
        var claimed = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1, "worker-a"), (claimed!.State, claimed.Attempt, claimed.AttemptedBy));

        await dying.CrashAsync();
        Assert.Equal("worker-a", await FireHolderAsync(claimed.FireInstanceId!, cancellationToken));
        Assert.Equal(1, await OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            "SELECT count(*) FROM grimoire_operations.qrtz_scheduler_state WHERE instance_name = 'worker-a'",
            cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));

        var observer = (await harness.StartWebAsync("web-1", cancellationToken)).CreateReconciler();
        await harness.PumpForAsync(TimeSpan.FromSeconds(10), cancellationToken);
        await observer.ReconcileAsync(cancellationToken);
        await harness.PumpForAsync(JobReconciler.StuckGrace - TimeSpan.FromMinutes(1), cancellationToken, TimeSpan.FromSeconds(5));
        await observer.ReconcileAsync(cancellationToken);
        var waiting = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (waiting!.State, waiting.Attempt));
        Assert.Empty(waiting.Errors);

        await harness.PumpForAsync(TimeSpan.FromMinutes(1), cancellationToken, TimeSpan.FromSeconds(5));
        await observer.ReconcileAsync(cancellationToken);
        var rescued = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Retryable, 1), (rescued!.State, rescued.Attempt));
        Assert.Equal([StoppedAttemptOne], rescued.Errors);
        Assert.Contains($"trigger:job-{job.Id}-2", await OperationsTestDatabase.AttemptTriggersAsync(fixture, job.Id, cancellationToken));

        await harness.StartWorkerAsync("worker-b", cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
        AssertStoppedAttemptSource(harness, "reconciler");

        // worker-b's cluster recovery re-fired attempt 1, which found the row past that attempt.
        var skipped = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1611);
        Assert.Matches("outcome=(attempt_moved_on|final_state) ", skipped.SearchableText);
    }

    /// <summary>
    /// A trigger Quartz.NET left in its <c>ERROR</c> state never fires. The reconciler removes it
    /// with a log event, then recreates the job's attempt trigger, and the job runs once.
    /// </summary>
    [Theory]
    [InlineData("attempt")]
    [InlineData("recovery")]
    public async Task ErroredTriggerIsRemovedAndTheJobRunsOnce(string trigger)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var job = await web.EnqueueAsync(OperationsTestKinds.Effect, $"errored-{trigger}", $"errored-{trigger}", cancellationToken);
        var group = "jobs";
        if (trigger == "recovery")
        {
            await DeleteAttemptTriggersAsync(job.Id, cancellationToken);
            await AddRecoveryTriggerAsync(web, job, harness.Time.GetUtcNow().AddHours(1), cancellationToken);
            group = SchedulerConstants.DefaultRecoveryGroup;
        }

        await OperationsTestDatabase.ExecuteAsync(
            fixture.AdminConnectionString,
            "UPDATE grimoire_operations.qrtz_triggers SET trigger_state = 'ERROR' WHERE trigger_group = @group",
            cancellationToken,
            ("group", group));

        await harness.StartWorkerAsync("worker-1", cancellationToken);
        await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        var removed = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1618);
        Assert.Contains($"jobId={job.Id}", removed.SearchableText, StringComparison.Ordinal);
        Assert.Contains($"trigger={trigger}", removed.SearchableText, StringComparison.Ordinal);
        Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
    }

    /// <summary>
    /// The lost-trigger pass pages through every candidate: a full page of jobs held back by
    /// pending recovery triggers no longer hides a later job whose trigger is lost.
    /// </summary>
    [Fact]
    public async Task LostTriggerBehindAFullPageOfRecoveringJobsIsStillRestored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        await OperationsTestDatabase.ExecuteAsync(
            fixture.AdminConnectionString,
            """
            INSERT INTO grimoire_operations.jobs
                (kind, queue, args, args_version, state, attempt, max_attempts, errors, inserted_at, scheduled_at)
            SELECT @kind, @queue, '{"label":"held"}'::jsonb, 1, 'available', 0, 3, '[]'::jsonb, now(), now()
            FROM generate_series(1, @count)
            """,
            cancellationToken,
            ("kind", OperationsTestKinds.Effect.Kind),
            ("queue", OperationsTestKinds.Effect.Queue),
            ("count", JobReconciler.PageSize));
        var held = await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Effect.Kind, cancellationToken);
        Assert.Equal(JobReconciler.PageSize, held.Count);
        var later = harness.Time.GetUtcNow().AddHours(1);
        foreach (var id in held)
        {
            await AddRecoveryTriggerAsync(web, id, OperationsTestKinds.Effect.Queue, later, cancellationToken);
        }

        var lost = await web.EnqueueAsync(OperationsTestKinds.Effect, "behind-the-page", "behind-the-page", cancellationToken);
        await DeleteAttemptTriggersAsync(lost.Id, cancellationToken);
        Assert.True(lost.Id > held.Max());

        await web.CreateReconciler().ReconcileAsync(cancellationToken);
        Assert.Equal([$"trigger:job-{lost.Id}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, lost.Id, cancellationToken));
        var restored = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1608);
        Assert.Contains($"jobId={lost.Id}", restored.SearchableText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Case 20: the handler's one-hour timeout records an ordinary attempt failure (no recovery
    /// firing), while a shutdown cancellation writes nothing (and leaves one).
    /// </summary>
    [Fact]
    public async Task Case20TimeoutIsAnOrdinaryFailureWhileShutdownWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (call, token) =>
            call.Attempt == 1 ? Task.Delay(Timeout.InfiniteTimeSpan, token) : Task.CompletedTask;
        var worker = await harness.StartWorkerAsync("worker-a", cancellationToken);

        var timedOut = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-20-timeout", "case-20-timeout", cancellationToken);

        // The runner starts the attempt's timer just before it calls the handler. Wait for that
        // call in short steps, advance exactly the timeout, and let the failure land with the
        // clock still, so a busy machine cannot carry the clock past the timer before the write.
        await harness.PumpUntilAsync(
            () => Task.FromResult(harness.Script.CallsFor(timedOut.Id) == 1), cancellationToken, TimeSpan.FromMilliseconds(100));
        await harness.PumpForAsync(QueuedJobRunner.AttemptTimeout, cancellationToken, TimeSpan.FromMinutes(1));
        TestJobRow? failed = null;
        await OperationsHarness.WaitWithoutAdvancingAsync(
            async () => (failed = await OperationsTestDatabase.ReadJobAsync(fixture, timedOut.Id, cancellationToken))?.State == JobStates.Retryable,
            cancellationToken);
        Assert.Equal([QueuedJobRunner.TimedOutError], failed!.Errors);
        Assert.InRange(failed.ErrorTimes[0] - failed.AttemptedAt!.Value, QueuedJobRunner.AttemptTimeout, QueuedJobRunner.AttemptTimeout.Add(TimeSpan.FromMinutes(1)));
        Assert.Equal(0, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));
        await harness.AssertTerminalAsync(timedOut.Id, JobStates.Completed, attempts: 2, effects: 1, cancellationToken);

        var interrupted = await worker.EnqueueAsync(OperationsTestKinds.Effect, "case-20-shutdown", "case-20-shutdown", cancellationToken);
        await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(interrupted.Id) == 1), cancellationToken);
        await worker.StopAsync();
        var stopped = await OperationsTestDatabase.ReadJobAsync(fixture, interrupted.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (stopped!.State, stopped.Attempt));
        Assert.Empty(stopped.Errors);
        Assert.Equal(1, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.EffectCountAsync(fixture, interrupted.Id, cancellationToken));
    }

    /// <summary>
    /// A shutdown is decided by the scheduler's token, not by the exception type: a handler that
    /// surfaces the cancellation as some other error still makes the runner write nothing, and
    /// Quartz stores the recovery firing.
    /// </summary>
    [Fact]
    public async Task ShutdownSurfacedAsAnotherErrorWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static async (call, token) =>
        {
            if (call.Attempt == 1)
            {
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }
                catch (OperationCanceledException cancelled)
                {
                    throw new InvalidOperationException("the connection closed mid-command", cancelled);
                }
            }
        };
        var worker = await harness.StartWorkerAsync("worker-a", cancellationToken);
        var job = await worker.EnqueueAsync(OperationsTestKinds.Effect, "shutdown-wrapped", "shutdown-wrapped", cancellationToken);
        await harness.PumpUntilAsync(() => Task.FromResult(harness.Script.CallsFor(job.Id) == 1), cancellationToken);

        await worker.StopAsync();
        var stopped = await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (stopped!.State, stopped.Attempt));
        Assert.Empty(stopped.Errors);
        Assert.Equal(1, await OperationsTestDatabase.RecoveryTriggerCountAsync(fixture, cancellationToken));
        Assert.Contains(harness.Logs.Entries, static entry => entry.EventId.Id == 1612);
        Assert.DoesNotContain(harness.Logs.Entries, static entry => entry.EventId.Id is 1604 or 1605);
    }

    /// <summary>The job stays <c>executing</c> through four minutes of the reconciler's five-minute grace.</summary>
    private static async Task AssertNotRescuedWithinGraceAsync(OperationsHarness harness, long jobId, CancellationToken cancellationToken)
    {
        await harness.PumpForAsync(JobReconciler.StuckGrace - TimeSpan.FromMinutes(1), cancellationToken, TimeSpan.FromSeconds(5));
        var row = await OperationsTestDatabase.ReadJobAsync(harness.Fixture, jobId, cancellationToken);
        Assert.Equal((JobStates.Executing, 1), (row!.State, row.Attempt));
        Assert.Empty(row.Errors);
    }

    private static void AssertStoppedAttemptSource(OperationsHarness harness, string source)
    {
        var recorded = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1607);
        Assert.Contains($"outcome={source}", recorded.SearchableText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Counts triggers that can still fire the job: its attempt triggers and any recovery
    /// trigger. Scoped to the job so a recurring schedule that fires while the fake clock
    /// crosses its boundary (the daily Catalog schedules at midnight UTC) does not count.
    /// </summary>
    private Task<long> FireableTriggersAsync(long jobId, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<long>(
            fixture,
            """
            SELECT count(*) FROM grimoire_operations.qrtz_triggers
            WHERE sched_name = 'grimoire'
              AND ((trigger_group = 'jobs' AND trigger_name LIKE @pattern) OR trigger_group = 'RECOVERING_JOBS')
              AND trigger_state IN ('WAITING', 'ACQUIRED', 'BLOCKED')
            """,
            cancellationToken,
            ("pattern", $"job-{jobId}-%"));

    private Task<string> FireHolderAsync(string fireInstanceId, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<string>(
            fixture,
            "SELECT instance_name FROM grimoire_operations.qrtz_fired_triggers WHERE entry_id = @entry",
            cancellationToken,
            ("entry", fireInstanceId));

    /// <summary>
    /// Waits, on real time, until the instance has checked in no earlier than one second before
    /// the fake clock's time when the wait began.
    /// </summary>
    /// <remarks>
    /// A check-in stores the time it read before its write, and Quartz sleeps on the fake clock.
    /// When the clock moves on between that read and the loop's next sleep, the check-in lands
    /// stale and the loop parks on a fake-clock sleep (its short pause, or an interval timer due
    /// a minute late) that nothing else advances; a longer sleep, such as the back-off after a
    /// failed check-in, still fails at the ceiling. So while the check-in stays stale for half a
    /// second of real time, the wait moves the clock one check-in interval (the harness's
    /// one-second <c>CheckinInterval</c>), at most <see cref="MaxCheckinNudges"/> times. Any
    /// check-in after a nudge reads a time at or past the start, however slowly it is written,
    /// and the nudges keep the fake clock within six seconds of it, inside the reconciler's
    /// liveness bound of the interval plus seven and a half seconds.
    /// </remarks>
    private static async Task WaitForFreshCheckinAsync(OperationsHarness harness, string instanceId, CancellationToken cancellationToken)
    {
        var clock = harness.Clock!;
        var floor = clock.GetUtcNow().UtcTicks - TimeSpan.TicksPerSecond;
        var started = DateTimeOffset.UtcNow;
        var staleSince = started;
        var nudges = 0;
        while (true)
        {
            if (await LastCheckinAsync(harness, instanceId, cancellationToken) >= floor)
            {
                return;
            }

            if (DateTimeOffset.UtcNow - started > OperationsHarness.RealTimeLimit)
            {
                throw new TimeoutException($"{instanceId} did not check in after {nudges} nudge(s) of the clock.");
            }

            if (nudges < MaxCheckinNudges && DateTimeOffset.UtcNow - staleSince > TimeSpan.FromMilliseconds(500))
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                nudges++;
                staleSince = DateTimeOffset.UtcNow;
                harness.Output.WriteLine($"{instanceId} check-in stale: clock nudged ({nudges})");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }

    /// <summary>The most a check-in wait moves the fake clock, in one-second check-in intervals.</summary>
    private const int MaxCheckinNudges = 5;

    private static Task<long> LastCheckinAsync(OperationsHarness harness, string instanceId, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<long>(
            harness.Fixture,
            "SELECT coalesce(max(last_checkin_time), 0) FROM grimoire_operations.qrtz_scheduler_state WHERE instance_name = @instance",
            cancellationToken,
            ("instance", instanceId));

    private Task DeleteAttemptTriggersAsync(long jobId, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ExecuteAsync(
            fixture.AdminConnectionString,
            "DELETE FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs' AND trigger_name LIKE @pattern",
            cancellationToken,
            ("pattern", $"job-{jobId}-%"));

    /// <summary>A pending Quartz recovery trigger for the job's first attempt, as cluster recovery writes one.</summary>
    private static Task AddRecoveryTriggerAsync(
        OperationsNode node,
        JobSummary job,
        DateTimeOffset startAt,
        CancellationToken cancellationToken) =>
        AddRecoveryTriggerAsync(node, job.Id, job.Queue, startAt, cancellationToken);

    private static async Task AddRecoveryTriggerAsync(
        OperationsNode node,
        long jobId,
        string queue,
        DateTimeOffset startAt,
        CancellationToken cancellationToken)
    {
        var scheduler = await node.Scheduler.GetAsync(cancellationToken);
        await scheduler.ScheduleTrigger(
            TriggerBuilder.Create(node.Services.GetRequiredService<TimeProvider>())
                .WithIdentity($"recover_test_{jobId}", SchedulerConstants.DefaultRecoveryGroup)
                .ForJob(OperationsJobKeys.Queue(queue))
                .StartAt(startAt)
                .UsingJobData(OperationsJobKeys.JobIdKey, jobId)
                .UsingJobData(OperationsJobKeys.AttemptKey, 1)
                .Build(),
            TriggerConflict.Throw,
            cancellationToken);
    }

    /// <summary>
    /// What Quartz cluster recovery does for a dead instance, without the recovery trigger: the
    /// fired entries and check-in row go, its completed trigger is removed, and the queue's
    /// blocked triggers are released. Only the reconciler can now rescue the claimed attempt.
    /// </summary>
    private Task MimicLostQuartzRecoveryAsync(string instanceId, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ExecuteAsync(
            fixture.AdminConnectionString,
            """
            DELETE FROM grimoire_operations.qrtz_triggers t
            USING grimoire_operations.qrtz_fired_triggers f
            WHERE f.instance_name = @instance AND t.sched_name = f.sched_name
              AND t.trigger_name = f.trigger_name AND t.trigger_group = f.trigger_group;
            UPDATE grimoire_operations.qrtz_triggers SET trigger_state = 'WAITING' WHERE trigger_state = 'BLOCKED';
            DELETE FROM grimoire_operations.qrtz_fired_triggers WHERE instance_name = @instance;
            DELETE FROM grimoire_operations.qrtz_scheduler_state WHERE instance_name = @instance;
            """,
            cancellationToken,
            ("instance", instanceId));
}
