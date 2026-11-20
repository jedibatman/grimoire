using System.Data;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Decision 14's in-process failure injection, atomic intent and uniqueness: cases 1, 2, 6,
/// 7, and 8. Each case asserts the business-effect count, the job's terminal state and
/// attempts, and that no trigger is orphaned.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class JobIntentPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    /// <summary>Case 1: a throw before commit leaves no business row, job, or trigger.</summary>
    [Theory]
    [InlineData("after_enqueue")]
    [InlineData("before_enqueue_schedule")]
    public async Task Case01ThrowBeforeCommitLeavesNoBusinessRowJobOrTrigger(string where)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        if (where == "before_enqueue_schedule")
        {
            web.Faults.On(OperationsFaultPoint.BeforeEnqueueSchedule, static (_, _) => throw new InvalidOperationException("injected"));
        }

        await using (var connection = new NpgsqlConnection(fixture.TargetWebConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await OperationsTestDatabase.InsertEffectAsync(
                connection, transaction, new TestJobCall(0, "business", 0, "web-1", "case-1"), cancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                using var result = await web.Enqueuer.EnqueueAsync(
                    transaction,
                    new JobRequest<TestArgs>(OperationsTestKinds.Effect.Kind, new TestArgs("case-1"), "case-1"),
                    cancellationToken);
                throw new InvalidOperationException("the caller fails before commit");
            });
        }

        Assert.Equal(0, await OperationsTestDatabase.EffectCountAsync(fixture, "case-1", cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs'", cancellationToken));
    }

    /// <summary>
    /// The enqueue runs only where the server reports <c>READ COMMITTED</c>, whatever the
    /// transaction object says: a stricter begin, and a READ COMMITTED begin that the first
    /// statement raised with <c>SET TRANSACTION</c>, are both refused before any job statement,
    /// leaving no job or trigger.
    /// </summary>
    [Theory]
    [InlineData("repeatable_read")]
    [InlineData("serializable")]
    [InlineData("raised_by_set_transaction")]
    public async Task EnqueueRefusesATransactionTheServerDoesNotRunAtReadCommitted(string how)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        await using (var connection = new NpgsqlConnection(fixture.TargetWebConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(
                how switch
                {
                    "repeatable_read" => IsolationLevel.RepeatableRead,
                    "serializable" => IsolationLevel.Serializable,
                    _ => IsolationLevel.ReadCommitted,
                },
                cancellationToken);
            if (how == "raised_by_set_transaction")
            {
                await using var raise = new NpgsqlCommand("SET TRANSACTION ISOLATION LEVEL SERIALIZABLE", connection, transaction);
                await raise.ExecuteNonQueryAsync(cancellationToken);
                Assert.Equal(IsolationLevel.ReadCommitted, transaction.IsolationLevel);
            }

            var refused = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                using var result = await web.Enqueuer.EnqueueAsync(
                    transaction,
                    new JobRequest<TestArgs>(OperationsTestKinds.Effect.Kind, new TestArgs("isolation"), "isolation"),
                    cancellationToken);
            });
            Assert.Contains("READ COMMITTED", refused.Message, StringComparison.Ordinal);
            await transaction.CommitAsync(cancellationToken);
        }

        Assert.Equal(0, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs'", cancellationToken));
    }

    /// <summary>
    /// A begin without a level is accepted only because Npgsql begins it explicitly at
    /// <c>READ COMMITTED</c>, even when the session's default is stricter; the server check
    /// confirms it.
    /// </summary>
    [Fact]
    public async Task EnqueueAcceptsAnUnspecifiedBeginThatTheServerRunsAtReadCommitted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        await using (var connection = new NpgsqlConnection(fixture.TargetWebConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using (var strict = new NpgsqlCommand("SET default_transaction_isolation = 'serializable'", connection))
            {
                await strict.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            using var result = await web.Enqueuer.EnqueueAsync(
                transaction,
                new JobRequest<TestArgs>(OperationsTestKinds.Effect.Kind, new TestArgs("unspecified"), "unspecified"),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        Assert.Equal(1, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
    }

    /// <summary>Case 2: a stop after commit and before the first fire; the job runs once after restart.</summary>
    [Fact]
    public async Task Case02StopAfterCommitBeforeFirstFireRunsOnceAfterRestart()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var first = await harness.StartWorkerAsync("worker-1", cancellationToken);
        var job = await first.EnqueueAsync(
            OperationsTestKinds.Effect, "case-2", "case-2", cancellationToken, harness.Time.GetUtcNow().AddMinutes(5));
        Assert.Equal(JobStates.Scheduled, job.State);
        await first.StopAsync();

        await harness.PumpForAsync(TimeSpan.FromMinutes(10), cancellationToken, TimeSpan.FromSeconds(30));
        Assert.Equal(JobStates.Scheduled, (await OperationsTestDatabase.ReadJobAsync(fixture, job.Id, cancellationToken))!.State);

        await harness.StartWorkerAsync("worker-2", cancellationToken);
        var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal("worker-2", row.AttemptedBy);
        Assert.Equal(1, harness.Script.CallsFor(job.Id));
    }

    /// <summary>Case 6: fifty parallel enqueues in one partition create one job and one trigger.</summary>
    [Fact]
    public async Task Case06FiftyParallelEnqueuesInOnePartitionCreateOneJob()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(index =>
            Task.Run(() => web.EnqueueAsync(OperationsTestKinds.Effect, $"case-6-{index}", "case-6", cancellationToken), cancellationToken)));

        var jobId = Assert.Single(results.Select(static job => job.Id).Distinct());
        Assert.Equal(1, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
        Assert.Equal([$"trigger:job-{jobId}-1"], await OperationsTestDatabase.AttemptTriggersAsync(fixture, jobId, cancellationToken));
        Assert.False(web.Scheduler.IsStarted);

        await harness.StartWorkerAsync("worker-1", cancellationToken);
        await harness.AssertTerminalAsync(jobId, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
        Assert.Equal(1, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
    }

    /// <summary>
    /// Case 7: two schedulers, one started. Web builds its scheduler to enqueue but never
    /// starts it, never executes, and each trigger runs once on the worker.
    /// </summary>
    [Fact]
    public async Task Case07TwoSchedulersWithOneStartedRunEachTriggerOnceOnTheWorker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var worker = await harness.StartWorkerAsync("worker-1", cancellationToken);

        var jobs = new List<JobSummary>();
        for (var index = 0; index < 10; index++)
        {
            jobs.Add(await web.EnqueueAsync(OperationsTestKinds.Effect, $"case-7-{index}", $"case-7-{index}", cancellationToken));
        }

        foreach (var job in jobs)
        {
            var row = await harness.AssertTerminalAsync(job.Id, JobStates.Completed, attempts: 1, effects: 1, cancellationToken);
            Assert.Equal("worker-1", row.AttemptedBy);
        }

        Assert.Equal(["worker-1"], await OperationsTestDatabase.EffectNodesAsync(fixture, cancellationToken));
        Assert.All(harness.Script.Calls, static call => Assert.Equal("worker-1", call.Node));
        Assert.False(web.Scheduler.IsStarted);
        Assert.Equal(SchedulerStatus.Created, (await web.Scheduler.GetAsync(cancellationToken)).Status);
        Assert.True(worker.Scheduler.IsStarted);
    }

    /// <summary>
    /// The before-schedule continuation (task 4.1, for Decision 9's signal evaluation): it runs
    /// once, on the caller's transaction, after the job row exists and before its trigger, so
    /// a business row can link the job and the schedule stays last; on a partition conflict it
    /// gets the existing job and nothing is scheduled.
    /// </summary>
    [Fact]
    public async Task BeforeScheduleLinksTheJobBeforeItsTriggerAndOnConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);
        var seen = new List<(long JobId, bool Conflict, long JobRows, long Triggers)>();

        for (var round = 0; round < 2; round++)
        {
            await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            using var result = await web.Enqueuer.EnqueueAsync(
                transaction,
                new JobRequest<TestArgs>(OperationsTestKinds.Effect.Kind, new TestArgs("linked"), "linked"),
                async (job, conflict, token) =>
                {
                    seen.Add((
                        job.Id,
                        conflict,
                        await CountAsync(connection, transaction, $"SELECT count(*) FROM grimoire_operations.jobs WHERE id = {job.Id}", token),
                        await CountAsync(connection, transaction, "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs'", token)));
                    // The business row references the job through a foreign key, as a
                    // signal evaluation's target_snapshot_job_id does.
                    await using var link = new NpgsqlCommand(
                        "INSERT INTO ops_test.audits (job_id, label) VALUES (@job, 'linked')", connection, transaction);
                    link.Parameters.AddWithValue("job", job.Id);
                    await link.ExecuteNonQueryAsync(token);
                },
                cancellationToken);
            Assert.Equal(round == 1, result.Conflict);
            await transaction.CommitAsync(cancellationToken);
        }

        Assert.Equal(2, seen.Count);
        Assert.Equal(seen[0].JobId, seen[1].JobId);
        Assert.Equal((false, 1L, 0L), (seen[0].Conflict, seen[0].JobRows, seen[0].Triggers));
        Assert.Equal((true, 1L, 1L), (seen[1].Conflict, seen[1].JobRows, seen[1].Triggers));
        Assert.Equal(2, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, $"SELECT count(*) FROM ops_test.audits WHERE label = 'linked' AND job_id = {seen[0].JobId}", cancellationToken));
        Assert.Equal(1, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
        Assert.Single(await OperationsTestDatabase.AttemptTriggersAsync(fixture, seen[0].JobId, cancellationToken));
    }

    /// <summary>A throwing continuation ends the enqueue before any schedule; rollback leaves nothing.</summary>
    [Fact]
    public async Task BeforeScheduleFailureSchedulesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, cancellationToken);
        var web = await harness.StartWebAsync("web-1", cancellationToken);

        await using (var connection = new NpgsqlConnection(fixture.TargetWebConnectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                using var result = await web.Enqueuer.EnqueueAsync(
                    transaction,
                    new JobRequest<TestArgs>(OperationsTestKinds.Effect.Kind, new TestArgs("refused"), "refused"),
                    static (_, _, _) => throw new InvalidOperationException("the business write failed"),
                    cancellationToken);
            });
            Assert.Equal(0, await CountAsync(
                connection, transaction, "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs'", cancellationToken));
            await transaction.RollbackAsync(cancellationToken);
        }

        Assert.Equal(0, await OperationsTestDatabase.JobCountAsync(fixture, cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.ScalarAsync<long>(
            fixture, "SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE trigger_group = 'jobs'", cancellationToken));
    }

    private static async Task<long> CountAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
