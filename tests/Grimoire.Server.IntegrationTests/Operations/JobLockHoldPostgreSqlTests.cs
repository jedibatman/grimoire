using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Decision 14's case 21, on real time (it waits on a real database lock and Quartz's firing
/// loop): an enqueue and a signal evaluation, each held at a test-released fault-point gate
/// before its enlisted schedule, do not delay an unrelated serial trigger that falls due while
/// they are held; and a command interceptor fails the case if any business command runs on
/// the transaction after the enlisted schedule.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class JobLockHoldPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private static readonly TimeSpan SerialDelay = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task Case21HeldEnlistedTransactionsDoNotDelayAnUnrelatedTriggerAndScheduleLast()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken, realTime: true);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = 0;
        web.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, async (_, _) =>
        {
            Interlocked.Increment(ref held);
            await release.Task;
        });

        var serial = await worker.EnqueueAsync(
            OperationsTestKinds.Serial, "case-21-serial", "case-21-serial", cancellationToken, DateTimeOffset.UtcNow + SerialDelay);
        var guard = new AfterScheduleGuard();
        Task<long> enqueue;
        Task<long> evaluation;
        try
        {
            enqueue = RunFlowAsync(web, guard, "enqueue", OperationsTestKinds.Effect, "case-21-enqueue", cancellationToken);
            evaluation = RunFlowAsync(web, guard, "evaluation", OperationsTestKinds.Signal, "global", cancellationToken);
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
        Assert.Equal(["enqueue", "evaluation"], guard.Scheduled.Order(StringComparer.Ordinal));
        await harness.AssertTerminalAsync(serial.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        await harness.AssertTerminalAsync(enqueued, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        await harness.AssertTerminalAsync(evaluated, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal(2, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM ops_test.audits WHERE label LIKE 'case-21-%'", cancellationToken));

        // The interceptor itself fails a flow that writes after its enlisted schedule.
        var probe = new AfterScheduleGuard();
        web.Faults.Clear(OperationsFaultPoint.BeforeEnqueueSchedule);
        await RunFlowAsync(web, probe, "late-write", OperationsTestKinds.Effect, "case-21-late", cancellationToken, writeAfterSchedule: true);
        Assert.Equal(["late-write"], probe.Violations.Select(static violation => violation.Flow));
    }

    /// <summary>
    /// One business flow on its own <c>READ COMMITTED</c> transaction, as Decision 9's signal
    /// evaluation shapes it: business writes first, then the enqueue, whose enlisted schedule
    /// is the last statement, then commit.
    /// </summary>
    private async Task<long> RunFlowAsync(
        OperationsNode node,
        AfterScheduleGuard guard,
        string flow,
        JobKind kind,
        string uniqueKey,
        CancellationToken cancellationToken,
        bool writeAfterSchedule = false)
    {
        await Task.Yield();
        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var options = new DbContextOptionsBuilder<DbContext>()
            .UseNpgsql(connection)
            .AddInterceptors(new AfterScheduleInterceptor(guard, flow))
            .Options;
        await using var business = new DbContext(options);
        await business.Database.UseTransactionAsync(transaction, cancellationToken);
        await business.Database.ExecuteSqlAsync(
            $"INSERT INTO ops_test.audits (label) VALUES ({"case-21-" + flow})",
            cancellationToken);

        using var result = await node.Enqueuer.EnqueueAsync(
            transaction,
            new JobRequest<TestArgs>(kind.Kind, new TestArgs($"case-21-{flow}"), uniqueKey),
            cancellationToken);
        guard.MarkScheduled(flow);
        if (writeAfterSchedule)
        {
            await business.Database.ExecuteSqlAsync($"SELECT 1", cancellationToken);
            await transaction.RollbackAsync(cancellationToken);
            return result.Job.Id;
        }

        await transaction.CommitAsync(cancellationToken);
        return result.Job.Id;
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
