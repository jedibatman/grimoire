using System.Text.Json;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// In-process failure injection, retries, schedules, administrator recovery,
/// and retention: cases 5, 8, 9, 10, 11, 15, 17, and 18.
/// </summary>
[Collection(OperationsPostgreSqlTestGroup.Name)]
public sealed class JobLifecyclePostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    /// <summary>
    /// Case 5 ("An attempt runs past its timeout", and "Log a job through its lifecycle"): a
    /// five-attempt job whose every attempt outlasts the one-hour timeout is retried after the
    /// <c>15 + 2^n</c> second backoff with up to 10% jitter, then discarded with five timeout
    /// errors and no orphaned trigger. Each step writes one 1600-range event carrying the job
    /// id, kind, queue, and attempt, and none carries the arguments or connection details.
    /// </summary>
    [Fact]
    public async Task Case05TimeoutRetriesWithBackoffUntilDiscarded()
    {
        const string ArgsMarker = "case-5-args-marker";
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        harness.Script.Before = static (_, token) => Task.Delay(Timeout.InfiniteTimeSpan, token);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var job = await worker.EnqueueAsync(OperationsTestKinds.Patient, ArgsMarker, "case-5", cancellationToken);
        Assert.Equal(5, job.MaxAttempts);

        // The literal 15 + 2^n seconds for n = 1..4, the failed attempt's number.
        int[] backoffSeconds = [17, 19, 23, 31];
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var failed = await RunAttemptPastTimeoutAsync(harness, job.Id, attempt, JobStates.Retryable, cancellationToken);
            Assert.Equal(attempt, failed.Errors.Count);
            var expected = TimeSpan.FromSeconds(backoffSeconds[attempt - 1]);
            var backoff = failed.ScheduledAt - failed.ErrorTimes[attempt - 1];
            output.WriteLine($"attempt {attempt}: backoff {backoff.TotalSeconds:F3}s (base {expected.TotalSeconds}s)");
            Assert.InRange(backoff, expected, expected * 1.10);
            await AssertOnlyAttemptTriggerAsync(job.Id, attempt + 1, cancellationToken);
        }

        await RunAttemptPastTimeoutAsync(harness, job.Id, 5, JobStates.Discarded, cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Discarded, attempts: 5, effects: 0, cancellationToken);
        Assert.Equal(Enumerable.Repeat(QueuedJobRunner.TimedOutError, 5), row.Errors);
        Assert.Equal(5, harness.Script.CallsFor(job.Id));

        // One event per lifecycle step: enqueued once, claimed per attempt, a retry scheduled
        // after each of the first four failures, and discarded after the fifth.
        var events = harness.Logs.Entries
            .Where(entry => entry.EventId.Id is >= 1600 and <= 1699
                && entry.Properties.TryGetValue("jobId", out var id) && id is long value && value == job.Id)
            .ToList();
        int[] Attempts(int eventId) => [.. events
            .Where(entry => entry.EventId.Id == eventId)
            .Select(static entry => Convert.ToInt32(entry.Properties["attempt"], System.Globalization.CultureInfo.InvariantCulture))];
        Assert.Equal([0], Attempts(1600));
        Assert.Equal([1, 2, 3, 4, 5], Attempts(1602));
        Assert.Equal([1, 2, 3, 4], Attempts(1604));
        Assert.Equal([5], Attempts(1605));
        Assert.All(events.Where(static entry => entry.EventId.Id is 1600 or 1602 or 1604 or 1605), entry =>
        {
            Assert.Equal(OperationsTestKinds.Patient.Kind, entry.Properties["kind"]);
            Assert.Equal(OperationsTestKinds.Patient.Queue, entry.Properties["queue"]);
            Assert.NotNull(entry.Properties["attempt"]);
        });
        Assert.All(events, static entry =>
        {
            Assert.DoesNotContain(ArgsMarker, entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("\"label\"", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Password", entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Host=", entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Username=", entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(PostgreSqlFixture.DatabaseName, entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain(PostgreSqlFixture.WebRole, entry.SearchableText, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// Waits for <paramref name="attempt"/> to be claimed, fast-forwards to a minute before its
    /// one-hour timeout, then steps a second at a time until the job reaches
    /// <paramref name="state"/> at that attempt, so a retry due 17 seconds later is not missed.
    /// </summary>
    private static async Task<TestJobRow> RunAttemptPastTimeoutAsync(
        OperationsHarness harness,
        long jobId,
        int attempt,
        string state,
        CancellationToken cancellationToken)
    {
        var executing = await harness.WaitForJobAsync(
            jobId,
            row => row.State == JobStates.Executing && row.Attempt == attempt,
            cancellationToken,
            TimeSpan.FromSeconds(5),
            TimeSpan.FromMinutes(5));
        var remaining = executing.AttemptedAt!.Value + QueuedJobRunner.AttemptTimeout - harness.Time.GetUtcNow() - TimeSpan.FromMinutes(1);
        if (remaining >= TimeSpan.FromMinutes(1))
        {
            await harness.PumpForAsync(TimeSpan.FromMinutes(Math.Floor(remaining.TotalMinutes)), cancellationToken, TimeSpan.FromMinutes(1));
        }

        return await harness.WaitForJobAsync(
            jobId,
            row => row.State == state && row.Attempt == attempt,
            cancellationToken,
            TimeSpan.FromSeconds(1),
            TimeSpan.FromMinutes(5));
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

            // Two more schedule fires while it runs reuse it too. Pump until both have logged the
            // reuse, not for a fixed span: on a busy machine a fire can trail the clock.
            await harness.PumpUntilAsync(
                () => Task.FromResult(harness.Logs.Entries.Count(static entry => entry.EventId.Id == 1601) >= 3),
                cancellationToken,
                fakeLimit: TimeSpan.FromMinutes(5));
            Assert.Equal([scheduled], await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));

            // Hand over with the clock still: once no schedule fire is due or running, release the
            // job and wait for it to finish, so no fire can land between its completion and the
            // operator's enqueue below.
            await OperationsHarness.WaitWithoutAdvancingAsync(() => ScheduleQuietAsync("test-signal", harness.Time.GetUtcNow(), cancellationToken), cancellationToken);
            gate.TrySetResult();
            await OperationsHarness.WaitWithoutAdvancingAsync(
                async () => (await OperationsTestDatabase.ReadJobAsync(fixture, scheduled, cancellationToken))!.State == JobStates.Completed
                    && (await OperationsTestDatabase.AttemptTriggersAsync(fixture, scheduled, cancellationToken)).Count == 0,
                cancellationToken);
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

        // Fast-forward in minutes to a minute before the occurrence, then step a second at a
        // time across it. The enqueue stamps scheduled_at when it runs, and the fire shares
        // 00:00 with the daily Catalog schedules; at one-minute steps the clock outruns
        // Quartz's acquire, fire, and enqueue, and a fire acquired more than 60 seconds late
        // would be skipped as a misfire.
        var remaining = next!.Value - harness.Time.GetUtcNow() - TimeSpan.FromMinutes(1);
        await harness.PumpForAsync(TimeSpan.FromMinutes(Math.Floor(remaining.TotalMinutes)), cancellationToken, TimeSpan.FromMinutes(1));
        await harness.PumpUntilAsync(
            async () => (await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken)).Count > 0,
            cancellationToken,
            fakeLimit: TimeSpan.FromMinutes(5));
        var jobId = Assert.Single(await OperationsTestDatabase.JobIdsAsync(fixture, OperationsTestKinds.Signal.Kind, cancellationToken));
        var row = await harness.AssertTerminalAsync(jobId, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.InRange(row.ScheduledAt, next.Value, next.Value.AddMinutes(1));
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
        await AssertOnlyAttemptTriggerAsync(discarded.Id, 2, cancellationToken, dueNow: true);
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

    /// <summary>
    /// Case 11 ("Final jobs pass the retention boundary"): the prune deletes each final job
    /// seven days and one second past its final timestamp, keeps one exactly seven days old,
    /// and keeps every linked audit, the real <c>catalog_imports</c> one included, with a null
    /// job link. The final timestamps are set relative to the prune's own clock reading: its
    /// fire is held after the claim, before the handler reads the clock, while nothing
    /// advances the clock.
    /// </summary>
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
            ["completed_at"] = await InsertFinalJobAsync("completed", "completed_at", expired, cancellationToken),
            ["cancelled_at"] = await InsertFinalJobAsync("cancelled", "cancelled_at", expired, cancellationToken),
            ["discarded_at"] = await InsertFinalJobAsync("discarded", "discarded_at", expired, cancellationToken)
        };
        var boundary = await InsertFinalJobAsync("discarded", "discarded_at", now - JobPruneHandler.Retention, cancellationToken);
        var recent = await InsertFinalJobAsync("completed", "completed_at", kept, cancellationToken);
        var running = await InsertFinalJobAsync("retryable", "attempted_at", expired, cancellationToken);
        foreach (var jobId in old.Values.Append(recent))
        {
            await OperationsTestDatabase.ExecuteAsync(
                fixture.AdminConnectionString,
                "INSERT INTO ops_test.audits (job_id, label) VALUES (@id, 'audit')",
                cancellationToken,
                ("id", jobId));
        }

        var prunedImport = Guid.Parse("11000000-0000-0000-0000-0000000000a1");
        var boundaryImport = Guid.Parse("11000000-0000-0000-0000-0000000000a2");
        await fixture.ExecuteMigratorAsync(
            RecurringWorkSeed.Import(prunedImport, jobId: old["completed_at"]), cancellationToken);
        await fixture.ExecuteMigratorAsync(
            RecurringWorkSeed.Import(boundaryImport, jobId: boundary), cancellationToken);

        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        long pruneId = 0;
        var claimed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var proceed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Faults.On(OperationsFaultPoint.AfterClaim, async (jobId, _) =>
        {
            if (jobId == Interlocked.Read(ref pruneId))
            {
                claimed.TrySetResult();
                await proceed.Task;
            }
        });

        await using var connection = new Npgsql.NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using (var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
        {
            using var result = await worker.Enqueuer.EnqueueAsync(
                transaction,
                new JobRequest<JobPruneArgs>(JobPruneHandler.Kind, new JobPruneArgs(), JobPruneHandler.UniqueKey),
                cancellationToken);
            Interlocked.Exchange(ref pruneId, result.Job.Id);
            await transaction.CommitAsync(cancellationToken);
        }

        TestJobRow prune;
        try
        {
            await harness.PumpUntilAsync(() => Task.FromResult(claimed.Task.IsCompleted), cancellationToken);

            // The clock is still from here on: the prune's cutoff is exactly this reading minus seven days.
            var cutoff = harness.Time.GetUtcNow() - JobPruneHandler.Retention;
            foreach (var (column, jobId) in old)
            {
                await SetFinalAtAsync(jobId, column, cutoff - TimeSpan.FromSeconds(1), cancellationToken);
            }

            await SetFinalAtAsync(boundary, "discarded_at", cutoff, cancellationToken);
            proceed.TrySetResult();
            prune = await WaitWithoutAdvancingAsync(pruneId, JobStates.Completed, cancellationToken);
        }
        finally
        {
            proceed.TrySetResult();
        }

        Assert.Equal(1, prune.Attempt);
        foreach (var jobId in old.Values)
        {
            Assert.Null(await OperationsTestDatabase.ReadJobAsync(fixture, jobId, cancellationToken));
        }

        Assert.NotNull(await OperationsTestDatabase.ReadJobAsync(fixture, boundary, cancellationToken));
        Assert.NotNull(await OperationsTestDatabase.ReadJobAsync(fixture, recent, cancellationToken));
        Assert.NotNull(await OperationsTestDatabase.ReadJobAsync(fixture, running, cancellationToken));
        Assert.Equal(4, await OperationsTestDatabase.ScalarAsync<long>(fixture, "SELECT count(*) FROM ops_test.audits", cancellationToken));
        Assert.Equal(3, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM ops_test.audits WHERE job_id IS NULL", cancellationToken));

        // The real catalog import audit of a pruned job stays, unlinked; the boundary job's stays linked.
        Assert.Equal(1, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM public.catalog_imports WHERE id = @id AND job_id IS NULL", cancellationToken, ("id", prunedImport)));
        Assert.Equal(boundary, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT job_id FROM public.catalog_imports WHERE id = @id", cancellationToken, ("id", boundaryImport)));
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
    /// trigger, and the job runs once. The replacement shares the backoff trigger's name and is
    /// due now, and the retry reads the job back after its commit, so the test holds that fire
    /// before its claim until the retry has returned and the trigger tables are read; the proof
    /// of replacement is that attempt 2 then completes while the fake clock is still short of
    /// the backoff time.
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

        var retryReturned = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Faults.On(OperationsFaultPoint.BeforeFireRegistered, async (jobId, _) =>
        {
            if (jobId == job.Id)
            {
                await retryReturned.Task;
            }
        });
        try
        {
            var retried = await worker.Recovery.RetryAsync(job.Id, "cli", cancellationToken);
            Assert.Equal(JobRecoveryOutcome.Succeeded, retried.Outcome);
            Assert.Equal(JobStates.Available, retried.Job!.State);
            await AssertOnlyAttemptTriggerAsync(job.Id, 2, cancellationToken);
        }
        finally
        {
            retryReturned.TrySetResult();
        }

        // Step the clock in tenths of a second, stopping a second short of the backoff.
        await harness.WaitForJobAsync(
            job.Id,
            static row => row.State == JobStates.Completed,
            cancellationToken,
            TimeSpan.FromMilliseconds(100),
            failed.ScheduledAt - harness.Time.GetUtcNow() - TimeSpan.FromSeconds(1));
        Assert.True(harness.Time.GetUtcNow() < failed.ScheduledAt);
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
    /// firing, so a fired entry of the same name also counts. A trigger that is
    /// <paramref name="dueNow"/> may also have finished and been removed already, so no entry
    /// at all is accepted for it; the caller then proves the attempt ran.
    /// </summary>
    private async Task AssertOnlyAttemptTriggerAsync(
        long jobId,
        int attempt,
        CancellationToken cancellationToken,
        bool dueNow = false)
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

        if (!dueNow)
        {
            Assert.NotEmpty(names);
        }

        Assert.All(names, name => Assert.EndsWith(":" + expected, name, StringComparison.Ordinal));
        Assert.True(names.Count(static name => name.StartsWith("trigger:", StringComparison.Ordinal)) <= 1);
        Assert.True(names.Count(static name => name.StartsWith("fired:", StringComparison.Ordinal)) <= 1);
    }

    /// <summary>
    /// The schedule cannot fire while the clock stands still at <paramref name="now"/>, read in one
    /// statement (Quartz.NET stores fire times as UTC ticks). Either its next fire is later than
    /// now and no fire of it is running (an entry merely acquired waits for the clock), or its next
    /// fire is past the misfire threshold and not even acquired, so <c>DoNothing</c> skips it.
    /// </summary>
    private Task<bool> ScheduleQuietAsync(string name, DateTimeOffset now, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ScalarAsync<bool>(
            fixture,
            """
            WITH schedule AS (
                SELECT t.next_fire_time,
                       count(f.entry_id) AS entries,
                       count(f.entry_id) FILTER (WHERE f.state <> 'ACQUIRED') AS running
                FROM grimoire_operations.qrtz_triggers t
                LEFT JOIN grimoire_operations.qrtz_fired_triggers f
                    ON f.sched_name = t.sched_name AND f.trigger_group = t.trigger_group AND f.trigger_name = t.trigger_name
                WHERE t.sched_name = 'grimoire' AND t.trigger_group = @group AND t.trigger_name = @name
                GROUP BY t.next_fire_time)
            SELECT COALESCE(bool_or(
                (next_fire_time > @now AND running = 0) OR (next_fire_time < @misfired AND entries = 0)), false)
            FROM schedule
            """,
            cancellationToken,
            ("group", OperationsJobKeys.ScheduleTriggerGroup),
            ("name", OperationsJobKeys.Schedule(name).Name),
            ("now", now.UtcTicks),
            ("misfired", (now - OperationsQuartzConfiguration.MisfireThreshold).UtcTicks));

    private Task SetFinalAtAsync(long jobId, string column, DateTimeOffset at, CancellationToken cancellationToken) =>
        OperationsTestDatabase.ExecuteAsync(
            fixture.AdminConnectionString,
            $"UPDATE grimoire_operations.jobs SET {column} = @at WHERE id = @id",
            cancellationToken,
            ("at", at),
            ("id", jobId));

    /// <summary>Waits on real time alone, leaving the fake clock where it is.</summary>
    private async Task<TestJobRow> WaitWithoutAdvancingAsync(long jobId, string state, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (true)
        {
            var row = await OperationsTestDatabase.ReadJobAsync(fixture, jobId, cancellationToken);
            if (row?.State == state)
            {
                return row;
            }

            if (DateTimeOffset.UtcNow - started > OperationsHarness.RealTimeLimit)
            {
                throw new TimeoutException($"Job {jobId} did not reach {state} within {OperationsHarness.RealTimeLimit}.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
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
