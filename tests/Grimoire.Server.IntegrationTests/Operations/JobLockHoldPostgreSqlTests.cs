using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Signals;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Decision 14's case 21, on real time (it waits on a real database lock and Quartz's firing
/// loop): an enqueue and a signal evaluation, each held at a test-released fault-point gate
/// before its enlisted schedule, do not delay an unrelated serial trigger that falls due while
/// they are held; and a command interceptor fails the case if any business command runs on
/// the transaction after the enlisted schedule. The enqueue's own
/// <see cref="OperationsFaultPoint.AfterEnqueueSchedule"/> marks each flow scheduled. The
/// signal evaluation is the real Slice 4 <c>catalog.signal</c> job on a started worker, whose
/// <see cref="CatalogDbContext"/> carries the interceptor.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class JobLockHoldPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private static readonly TimeSpan SerialDelay = TimeSpan.FromSeconds(3);

    private static readonly Guid BaselineId = Guid.Parse("21000000-0000-0000-0000-0000000000b1");

    /// <summary>The flow a test-driven enqueue runs for, read by the after-schedule fault point.</summary>
    private static readonly AsyncLocal<(AfterScheduleGuard Guard, string Flow)?> CurrentFlow = new();

    [Fact]
    public async Task Case21HeldEnlistedTransactionsDoNotDelayAnUnrelatedTriggerAndScheduleLast()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken, realTime: true);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        await PauseRecurringSchedulesAsync(web, cancellationToken);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = 0;
        web.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, async (_, _) =>
        {
            Interlocked.Increment(ref held);
            await release.Task;
        });
        web.Faults.On(OperationsFaultPoint.AfterEnqueueSchedule, static (_, _) =>
        {
            if (CurrentFlow.Value is { } current)
            {
                current.Guard.MarkScheduled(current.Flow);
            }

            return Task.CompletedTask;
        });

        var serial = await worker.EnqueueAsync(
            OperationsTestKinds.Serial, "case-21-serial", "case-21-serial", cancellationToken, DateTimeOffset.UtcNow + SerialDelay);
        var guard = new AfterScheduleGuard();
        Task<long> enqueue;
        Task<long> evaluation;
        try
        {
            enqueue = RunFlowAsync(web, guard, "enqueue", OperationsTestKinds.Effect, "case-21-enqueue", cancellationToken);
            evaluation = RunFlowAsync(web, guard, "continuation", OperationsTestKinds.Signal, "global", cancellationToken, continuation: true);
            await harness.PumpUntilAsync(() => Task.FromResult(Volatile.Read(ref held) == 2), cancellationToken);

            // Both transactions hold their business rows and job rows, and neither holds
            // TRIGGER_ACCESS: another session takes it at once.
            Assert.True(await TriggerAccessIsFreeAsync(cancellationToken));

            var stopwatch = Stopwatch.StartNew();
            var completed = await harness.WaitForJobAsync(serial.Id, static row => row.State == JobStates.Completed, cancellationToken);
            output.WriteLine($"serial job completed {stopwatch.ElapsedMilliseconds} ms into the hold; fired {completed.AttemptedAt - completed.ScheduledAt} after due");
            Assert.Equal(2, Volatile.Read(ref held));
            Assert.False(enqueue.IsCompleted);
            Assert.False(evaluation.IsCompleted);
            Assert.InRange(completed.AttemptedAt!.Value - completed.ScheduledAt, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        }
        finally
        {
            release.TrySetResult();
        }

        var enqueued = await enqueue;
        var evaluated = await evaluation;
        Assert.Empty(guard.Violations);
        Assert.Equal(["continuation", "enqueue"], guard.Scheduled.Order(StringComparer.Ordinal));
        await harness.AssertTerminalAsync(serial.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        await harness.AssertTerminalAsync(enqueued, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        await harness.AssertTerminalAsync(evaluated, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal(2, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM ops_test.audits WHERE label LIKE 'case-21-%'", cancellationToken));

        // The continuation's business row links its job and commits with it.
        Assert.Equal(evaluated, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT job_id FROM ops_test.audits WHERE label = 'case-21-continuation'", cancellationToken));

        // The interceptor itself fails a flow that writes after its enlisted schedule.
        var probe = new AfterScheduleGuard();
        web.Faults.Clear(OperationsFaultPoint.BeforeEnqueueSchedule);
        await RunFlowAsync(web, probe, "late-write", OperationsTestKinds.Effect, "case-21-late", cancellationToken, writeAfterSchedule: true);
        Assert.Equal(["late-write"], probe.Violations.Select(static violation => violation.Flow));
    }

    /// <summary>
    /// One business flow on its own <c>READ COMMITTED</c> transaction: business writes first,
    /// either before the plain enqueue or, with <paramref name="continuation"/>, in the
    /// enqueue's before-schedule continuation linked to the new job, as Decision 9's signal
    /// evaluation shapes it; then the enlisted schedule as the last statement, then commit.
    /// </summary>
    private async Task<long> RunFlowAsync(
        OperationsNode node,
        AfterScheduleGuard guard,
        string flow,
        JobKind kind,
        string uniqueKey,
        CancellationToken cancellationToken,
        bool writeAfterSchedule = false,
        bool continuation = false)
    {
        await Task.Yield();
        CurrentFlow.Value = (guard, flow);
        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseNpgsql(connection)
            .AddInterceptors(new AfterScheduleInterceptor(guard, flow))
            .Options;
        await using var business = new DbContext(options);
        await business.Database.UseTransactionAsync(transaction, cancellationToken);
        var request = new JobRequest<TestArgs>(kind.Kind, new TestArgs($"case-21-{flow}"), uniqueKey);
        JobEnqueueResult result;
        if (continuation)
        {
            result = await node.Enqueuer.EnqueueAsync(
                transaction,
                request,
                async (job, _, token) => await business.Database.ExecuteSqlAsync(
                    $"INSERT INTO ops_test.audits (job_id, label) VALUES ({job.Id}, {"case-21-" + flow})",
                    token),
                cancellationToken);
        }
        else
        {
            await business.Database.ExecuteSqlAsync(
                $"INSERT INTO ops_test.audits (label) VALUES ({"case-21-" + flow})",
                cancellationToken);
            result = await node.Enqueuer.EnqueueAsync(transaction, request, cancellationToken);
        }

        using var enqueued = result;
        Assert.Contains(flow, guard.Scheduled);
        if (writeAfterSchedule)
        {
            await business.Database.ExecuteSqlAsync($"SELECT 1", cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return result.Job.Id;
        }

        await transaction.CommitAsync(cancellationToken);
        return result.Job.Id;
    }

    /// <summary>
    /// Case 21 against the real Slice 4 signal command: a started worker runs a
    /// <c>catalog.signal</c> job whose evaluation queues a snapshot refresh, and is held at
    /// <see cref="OperationsFaultPoint.BeforeEnqueueSchedule"/> with its evaluation row and the
    /// new refresh job written and its completion recorded. While held, nothing holds
    /// <c>TRIGGER_ACCESS</c> and an unrelated serial trigger fires on time. Released, the
    /// evaluation, the signal job's completion, and the refresh job commit as one transaction
    /// with exactly one <c>job-{id}-1</c> trigger, and no catalog command follows the schedule.
    /// </summary>
    [Fact]
    public async Task Case21ASignalQueueDecisionHeldBeforeItsScheduleDelaysNothingAndCommitsAtomically()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var guard = new CatalogScheduleGuard();
        await using var harness = await CreateSignalHarnessAsync(guard, "default-cards-21.json", cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        await PauseRecurringSchedulesAsync(web, cancellationToken);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var heldRefresh = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFire = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshFired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, async (jobId, _) =>
        {
            heldRefresh.TrySetResult(jobId);
            await release.Task;
        });
        worker.Faults.On(OperationsFaultPoint.AfterEnqueueSchedule, (jobId, _) =>
        {
            guard.MarkScheduled(jobId);
            return Task.CompletedTask;
        });

        // The new refresh job's first fire waits here, before its claim, so its row and its
        // trigger stay as the signal transaction committed them.
        worker.Faults.On(OperationsFaultPoint.BeforeFireRegistered, async (jobId, _) =>
        {
            if (heldRefresh.Task.IsCompletedSuccessfully && jobId == heldRefresh.Task.Result)
            {
                refreshFired.TrySetResult();
                await releaseFire.Task;
            }
        });

        long refresh;
        long signal;
        JobSummary serial;
        try
        {
            serial = await web.EnqueueAsync(
                OperationsTestKinds.Serial, "case-21-signal-serial", "case-21-signal-serial", cancellationToken, DateTimeOffset.UtcNow + SerialDelay);
            signal = (await EnqueueAsync(web, CatalogJobKinds.SignalKind, new CatalogSignalJobArgs(), CatalogJobKinds.SignalUniqueKey, cancellationToken)).Id;
            refresh = await heldRefresh.Task.WaitAsync(OperationsHarness.RealTimeLimit, cancellationToken);

            // The evaluation row, the refresh job row, and the signal job's completion are
            // written on the held transaction, and it does not hold TRIGGER_ACCESS.
            Assert.Single(guard.EvaluationTransactions);
            Assert.True(await TriggerAccessIsFreeAsync(cancellationToken));

            var stopwatch = Stopwatch.StartNew();
            var completed = await harness.WaitForJobAsync(serial.Id, static row => row.State == JobStates.Completed, cancellationToken);
            output.WriteLine($"serial job completed {stopwatch.ElapsedMilliseconds} ms into the signal hold; fired {completed.AttemptedAt - completed.ScheduledAt} after due");
            Assert.InRange(completed.AttemptedAt!.Value - completed.ScheduledAt, TimeSpan.Zero, TimeSpan.FromSeconds(5));
            Assert.Equal(JobStates.Executing, (await OperationsTestDatabase.ReadJobAsync(fixture, signal, cancellationToken))!.State);
            Assert.Null(await OperationsTestDatabase.ReadJobAsync(fixture, refresh, cancellationToken));
            Assert.Empty(await EvaluationsAsync(cancellationToken));
        }
        finally
        {
            release.TrySetResult();
        }

        try
        {
            await refreshFired.Task.WaitAsync(OperationsHarness.RealTimeLimit, cancellationToken);

            Assert.Empty(guard.Violations);
            Assert.Equal([refresh], guard.ScheduledJobs);
            var evaluation = Assert.Single(await EvaluationsAsync(cancellationToken));
            Assert.Equal((CatalogSignalDecisions.Queue, (long?)refresh), (evaluation.Decision, evaluation.TargetSnapshotJobId));
            Assert.Equal(JobStates.Completed, (await OperationsTestDatabase.ReadJobAsync(fixture, signal, cancellationToken))!.State);
            Assert.Equal(JobStates.Available, (await OperationsTestDatabase.ReadJobAsync(fixture, refresh, cancellationToken))!.State);

            var transactions = await TransactionIdsAsync(evaluation.Id, [signal, refresh], cancellationToken);
            output.WriteLine($"xmin: evaluation, signal job, refresh job = {string.Join(", ", transactions)}");
            Assert.Single(transactions.Distinct());
            Assert.Equal([$"job-{refresh}-1"], await TriggerNamesAsync(refresh, cancellationToken));
        }
        finally
        {
            releaseFire.TrySetResult();
        }

        await harness.AssertTerminalAsync(serial.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
    }

    /// <summary>
    /// The <c>reuse</c> variant: incomplete snapshot work already holds the partition, so the
    /// evaluation links it, unchanged, and nothing is scheduled; the evaluation still commits
    /// with the signal job's completion.
    /// </summary>
    [Fact]
    public async Task Case21ASignalReuseDecisionLinksTheExistingJobAndSchedulesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var guard = new CatalogScheduleGuard();
        await using var harness = await CreateSignalHarnessAsync(guard, "default-cards-22.json", cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        await PauseRecurringSchedulesAsync(web, cancellationToken);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var enqueueFaults = 0;
        worker.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, (_, _) =>
        {
            Interlocked.Increment(ref enqueueFaults);
            return Task.CompletedTask;
        });
        worker.Faults.On(OperationsFaultPoint.AfterEnqueueSchedule, (jobId, _) =>
        {
            guard.MarkScheduled(jobId);
            return Task.CompletedTask;
        });

        // Scheduled an hour out, so the worker leaves it incomplete for the whole case.
        var existingArgs = new CatalogRefreshJobArgs(CatalogAuditValues.SnapshotSourceKind, Force: true);
        var existing = await EnqueueAsync(
            web, CatalogJobKinds.RefreshKind, existingArgs, CatalogJobKinds.RefreshUniqueKey(existingArgs), cancellationToken, DateTimeOffset.UtcNow.AddHours(1));
        var signal = await EnqueueAsync(web, CatalogJobKinds.SignalKind, new CatalogSignalJobArgs(), CatalogJobKinds.SignalUniqueKey, cancellationToken);
        await harness.WaitForJobAsync(signal.Id, static row => row.State == JobStates.Completed, cancellationToken);

        Assert.Empty(guard.Violations);
        Assert.Empty(guard.ScheduledJobs);
        Assert.Equal(0, Volatile.Read(ref enqueueFaults));
        var evaluation = Assert.Single(await EvaluationsAsync(cancellationToken));
        Assert.Equal((CatalogSignalDecisions.Reuse, (long?)existing.Id), (evaluation.Decision, evaluation.TargetSnapshotJobId));
        Assert.Equal([existing.Id], await OperationsTestDatabase.JobIdsAsync(fixture, CatalogJobKinds.RefreshKind, cancellationToken));
        Assert.Equal(existing.Args, (await web.Services.GetRequiredService<IJobReader>().GetAsync(existing.Id, cancellationToken))!.Args);
        Assert.Equal(JobStates.Scheduled, (await OperationsTestDatabase.ReadJobAsync(fixture, existing.Id, cancellationToken))!.State);
        Assert.Equal(["trigger:job-" + existing.Id + "-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, existing.Id, cancellationToken));
        Assert.Single((await TransactionIdsAsync(evaluation.Id, [signal.Id], cancellationToken)).Distinct());
    }

    /// <summary>
    /// The atomicity variant: a failure at <see cref="OperationsFaultPoint.BeforeEnqueueSchedule"/>
    /// rolls the whole signal transaction back, leaving no evaluation, no refresh job, and no
    /// trigger, and the signal attempt fails as an ordinary retryable failure.
    /// </summary>
    [Fact]
    public async Task Case21AFailureBeforeTheSignalScheduleRollsTheEvaluationBack()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var guard = new CatalogScheduleGuard();
        await using var harness = await CreateSignalHarnessAsync(guard, "default-cards-23.json", cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        await PauseRecurringSchedulesAsync(web, cancellationToken);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var thrownFor = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        worker.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, (jobId, _) =>
        {
            thrownFor.TrySetResult(jobId);
            throw new InvalidOperationException("case 21 failure before the signal schedule");
        });
        worker.Faults.On(OperationsFaultPoint.AfterEnqueueSchedule, (jobId, _) =>
        {
            guard.MarkScheduled(jobId);
            return Task.CompletedTask;
        });

        var signal = await EnqueueAsync(web, CatalogJobKinds.SignalKind, new CatalogSignalJobArgs(), CatalogJobKinds.SignalUniqueKey, cancellationToken);
        var failed = await harness.WaitForJobAsync(signal.Id, static row => row.State == JobStates.Retryable, cancellationToken);
        var refresh = await thrownFor.Task.WaitAsync(OperationsHarness.RealTimeLimit, cancellationToken);

        Assert.Equal(1, failed.Attempt);
        Assert.Contains("case 21 failure before the signal schedule", Assert.Single(failed.Errors), StringComparison.Ordinal);
        Assert.Single(guard.EvaluationTransactions);
        Assert.Empty(guard.ScheduledJobs);
        Assert.Empty(guard.Violations);
        Assert.Empty(await EvaluationsAsync(cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken, CatalogJobKinds.RefreshKind));
        Assert.Null(await OperationsTestDatabase.ReadJobAsync(fixture, refresh, cancellationToken));
        Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(fixture, refresh, cancellationToken));
    }

    /// <summary>
    /// A real-time harness whose nodes carry the Catalog module with a scripted Scryfall source
    /// (bulk metadata changed from the seeded baseline, so an evaluation decides <c>queue</c>)
    /// and <paramref name="guard"/> on every <see cref="CatalogDbContext"/>.
    /// </summary>
    private async Task<OperationsHarness> CreateSignalHarnessAsync(
        CatalogScheduleGuard guard,
        string changedFile,
        CancellationToken cancellationToken)
    {
        var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken, realTime: true);
        var scryfall = new FakeScryfallSource
        {
            BulkJson = FakeScryfallSource.Bulk($"https://data.scryfall.io/default-cards/{changedFile}", "2026-05-31T09:00:00Z", 1000)
        };
        harness.ConfigureNodes = services =>
        {
            services.AddSingleton<IScryfallSource>(scryfall);
            services.ConfigureDbContext<CatalogDbContext>(options => options.AddInterceptors(guard));
        };
        await fixture.ExecuteTargetMigratorAsync(RecurringWorkSeed.Import(BaselineId), cancellationToken);
        return harness;
    }

    /// <summary>
    /// Pauses the recurring-schedule trigger group in the shared store before the worker
    /// registers its schedules, so they are stored paused. Otherwise a daily Catalog schedule
    /// firing at midnight UTC mid-test would reach these tests' enqueue fault handlers.
    /// </summary>
    private static async Task PauseRecurringSchedulesAsync(OperationsNode node, CancellationToken cancellationToken)
    {
        var scheduler = await node.Scheduler.GetAsync(cancellationToken);
        await scheduler.PauseTriggerGroups(GroupMatcher<TriggerKey>.GroupEquals(OperationsJobKeys.ScheduleTriggerGroup), cancellationToken);
    }

    /// <summary>Enqueues on the node's own committed <c>READ COMMITTED</c> transaction.</summary>
    private static async Task<JobSummary> EnqueueAsync<TArgs>(
        OperationsNode node,
        string kind,
        TArgs args,
        string? uniqueKey,
        CancellationToken cancellationToken,
        DateTimeOffset? scheduledAt = null)
    {
        await using var connection = new NpgsqlConnection(node.Services.GetRequiredService<TargetPlatformConnection>().ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        using var result = await node.Enqueuer.EnqueueAsync(
            transaction,
            new JobRequest<TArgs>(kind, args, uniqueKey, scheduledAt),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result.Job;
    }

    private async Task<IReadOnlyList<(Guid Id, string Decision, long? TargetSnapshotJobId)>> EvaluationsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT id, decision, target_snapshot_job_id FROM public.catalog_refresh_signal_evaluations ORDER BY inserted_at, id",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<(Guid, string, long?)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetGuid(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt64(2)));
        }

        return rows;
    }

    /// <summary>The writing transaction (<c>xmin</c>) of the evaluation row, then of each job row.</summary>
    private async Task<IReadOnlyList<string>> TransactionIdsAsync(Guid evaluationId, long[] jobIds, CancellationToken cancellationToken)
    {
        var ids = new List<string>
        {
            await OperationsTestDatabase.ScalarAsync<string>(
                fixture,
                "SELECT xmin::text FROM public.catalog_refresh_signal_evaluations WHERE id = @id",
                cancellationToken,
                ("id", evaluationId))
        };
        foreach (var jobId in jobIds)
        {
            ids.Add(await OperationsTestDatabase.ScalarAsync<string>(
                fixture, "SELECT xmin::text FROM grimoire_operations.jobs WHERE id = @id", cancellationToken, ("id", jobId)));
        }

        return ids;
    }

    /// <summary>The distinct trigger names, stored or fired, for the job.</summary>
    private async Task<IReadOnlyList<string>> TriggerNamesAsync(long jobId, CancellationToken cancellationToken)
    {
        var entries = await OperationsTestDatabase.AttemptTriggersAsync(fixture, jobId, cancellationToken);
        output.WriteLine($"job {jobId} triggers: {string.Join(", ", entries)}");
        Assert.Contains($"trigger:job-{jobId}-1", entries);
        return [.. entries.Select(static entry => entry[(entry.IndexOf(':', StringComparison.Ordinal) + 1)..]).Distinct()];
    }

    private async Task<bool> TriggerAccessIsFreeAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var timeout = new NpgsqlCommand("SET LOCAL lock_timeout = '2s'", connection, transaction))
        {
            await timeout.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(
            """
            SELECT lock_name FROM grimoire_operations.qrtz_locks
            WHERE sched_name = 'grimoire' AND lock_name = 'TRIGGER_ACCESS' FOR UPDATE
            """,
            connection,
            transaction);
        try
        {
            // The row exists: the serial job's own enqueue scheduled through it.
            Assert.Equal("TRIGGER_ACCESS", await command.ExecuteScalarAsync(cancellationToken));
            return true;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return false;
        }
    }

    /// <summary>
    /// The interceptor on every <see cref="CatalogDbContext"/> of the signal harness: it records
    /// the transaction that inserts a signal evaluation and, once the enqueue's
    /// <see cref="OperationsFaultPoint.AfterEnqueueSchedule"/> has marked a schedule, records
    /// any further command on that transaction as a violation.
    /// </summary>
    private sealed class CatalogScheduleGuard : DbCommandInterceptor
    {
        private readonly ConcurrentQueue<DbTransaction> _evaluationTransactions = new();
        private readonly ConcurrentQueue<long> _scheduledJobs = new();
        private DbTransaction? _scheduled;

        public ConcurrentQueue<string> Violations { get; } = new();

        public IReadOnlyCollection<DbTransaction> EvaluationTransactions => _evaluationTransactions;

        public IReadOnlyList<long> ScheduledJobs => [.. _scheduledJobs];

        /// <summary>The latest evaluation transaction has scheduled <paramref name="jobId"/>'s trigger.</summary>
        public void MarkScheduled(long jobId)
        {
            _scheduledJobs.Enqueue(jobId);
            Volatile.Write(ref _scheduled, _evaluationTransactions.LastOrDefault());
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Check(command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Check(command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Check(command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }

        private void Check(DbCommand command)
        {
            if (command.Transaction is not { } transaction)
            {
                return;
            }

            if (ReferenceEquals(transaction, Volatile.Read(ref _scheduled)))
            {
                Violations.Enqueue(command.CommandText);
            }
            else if (command.CommandText.Contains("INSERT INTO", StringComparison.OrdinalIgnoreCase) &&
                     command.CommandText.Contains("catalog_refresh_signal_evaluations", StringComparison.Ordinal))
            {
                _evaluationTransactions.Enqueue(transaction);
            }
        }
    }

    /// <summary>Records the flows that have scheduled, and any business command after that.</summary>
    private sealed class AfterScheduleGuard
    {
        private readonly ConcurrentDictionary<string, bool> _scheduled = new(StringComparer.Ordinal);

        public ConcurrentQueue<(string Flow, string Command)> Violations { get; } = new();

        public IEnumerable<string> Scheduled => _scheduled.Keys;

        public void MarkScheduled(string flow) => _scheduled[flow] = true;

        public void Check(string flow, DbCommand command)
        {
            if (_scheduled.ContainsKey(flow))
            {
                Violations.Enqueue((flow, command.CommandText));
            }
        }
    }

    private sealed class AfterScheduleInterceptor(AfterScheduleGuard guard, string flow) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            guard.Check(flow, command);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            guard.Check(flow, command);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            guard.Check(flow, command);
            return base.ScalarExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
