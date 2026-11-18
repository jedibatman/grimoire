using System.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The spike's Enlistment and Lock-hold checks (design Decision 2): a trigger scheduled
/// through <c>EnlistTransaction</c> on the transaction an <c>OperationsDbContext</c> began
/// commits or rolls back with the business row that context saved, on the same backend,
/// and holding that transaction open for a second delays no unrelated trigger beyond it.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class SchedulerEnlistmentPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    /// <summary>The hold, measured from the moment the enlisted schedule holds the store lock.</summary>
    private static readonly TimeSpan Hold = TimeSpan.FromSeconds(1);

    /// <summary>How long after the commit the blocked trigger may fire: one acquisition round, with room for a cold CI host.</summary>
    private static readonly TimeSpan AfterCommitBound = TimeSpan.FromMilliseconds(1000);

    /// <summary>
    /// Same backend: while the context's transaction is open, the trigger and job rows the
    /// scheduler wrote carry that transaction's id as <c>xmin</c>, no other session sees
    /// them, and <c>pg_stat_activity</c> shows that transaction id on the context
    /// connection's <c>pg_backend_pid()</c>. A row whose <c>xmin</c> is an open transaction
    /// was written by that transaction, and a transaction runs on exactly one backend.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EnlistedScheduleCommitsOrRollsBackWithTheBusinessRowOnTheCallersBackend(bool commit)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);

        // The web role's unstarted scheduler, as web and command modes hold it.
        await using var factory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "web-enlist", new SpikeProbe());
        var scheduler = await factory.GetScheduler(cancellationToken);
        Assert.Equal(SchedulerStatus.Created, scheduler.Status);

        await using var context = OperationsSpikeDatabase.CreateContext(fixture.TargetWebConnectionString);

        // SaveChanges in a user transaction otherwise wraps its writes in a savepoint, whose
        // subtransaction id would be the business row's xmin. Off, every row this check
        // reads carries the one top-level transaction id.
        context.Database.AutoSavepointsEnabled = false;
        await using var efTransaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var transaction = (NpgsqlTransaction)efTransaction.GetDbTransaction();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        var backendPid = await OperationsSpikeDatabase.ScalarAsync<int>(
            connection, transaction, "SELECT pg_backend_pid()", cancellationToken);
        var transactionId = await OperationsSpikeDatabase.ScalarAsync<string>(
            connection, transaction, "SELECT pg_current_xact_id()::xid::text", cancellationToken);

        // The business row, saved through the context.
        var business = OperationsSpikeDatabase.NewJob("spike.enlistment");
        context.Jobs.Add(business);
        await context.SaveChangesAsync(cancellationToken);
        var jobId = business.Id;

        var job = OperationsSpikeDatabase.QueueJob("queue-enlist");
        var trigger = OperationsSpikeDatabase.AttemptTrigger(
            job, jobId, 1, TimeSpan.FromHours(1), DateTimeOffset.UtcNow.AddHours(1));

        using (scheduler.EnlistTransaction(efTransaction.GetDbTransaction()))
        {
            await scheduler.ScheduleJob(job, trigger, cancellationToken: cancellationToken);

            Assert.Equal(
                $"{transactionId}|{transactionId}|{transactionId}",
                await OperationsSpikeDatabase.ScalarAsync<string>(
                    connection,
                    transaction,
                    """
                    SELECT (SELECT xmin::text FROM grimoire_operations.qrtz_triggers
                            WHERE sched_name = 'grimoire' AND trigger_name = @trigger)
                        || '|' ||
                           (SELECT xmin::text FROM grimoire_operations.qrtz_job_details
                            WHERE sched_name = 'grimoire' AND job_name = 'queue-enlist')
                        || '|' ||
                           (SELECT xmin::text FROM grimoire_operations.jobs WHERE id = @job)
                    """,
                    cancellationToken,
                    ("trigger", trigger.Key.Name),
                    ("job", jobId)));
            Assert.Equal(0, await CountStoredAsync(trigger.Key.Name, jobId, cancellationToken));
            Assert.Equal(
                transactionId,
                await OperationsSpikeDatabase.ScalarAsync<string>(
                    fixture.TargetAdminConnectionString,
                    "SELECT backend_xid::text FROM pg_catalog.pg_stat_activity WHERE pid = @pid",
                    cancellationToken,
                    ("pid", backendPid)));
            output.WriteLine($"context pid={backendPid} xid={transactionId}; trigger, job detail, and business row written with xmin={transactionId}");

            if (commit)
            {
                await efTransaction.CommitAsync(cancellationToken);
            }
            else
            {
                await efTransaction.RollbackAsync(cancellationToken);
            }

            // The enlistment scope is disposed after the commit, as the API requires.
        }

        Assert.Equal(commit ? 3 : 0, await CountStoredAsync(trigger.Key.Name, jobId, cancellationToken));
        Assert.Equal(commit, await scheduler.Exists(trigger.Key, cancellationToken));
        await scheduler.Shutdown(false, cancellationToken);
    }

    /// <summary>
    /// A started worker's unrelated trigger, for a job that disallows concurrent execution
    /// (so its firing rounds take the store lock), falls due while another transaction
    /// holds an enlisted schedule open for one second. It waits for that transaction (it
    /// runs no earlier than the commit was requested) and runs within a bounded moment of
    /// the commit. Run times are read inside the job.
    /// </summary>
    [Fact]
    public async Task OneSecondEnlistedTransactionBlocksNoUnrelatedAcquisitionBeyondItself()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();
        await using var webFactory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "web-lock", probe);
        await using var workerFactory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "worker-lock", probe);
        var web = await webFactory.GetScheduler(cancellationToken);
        var worker = await workerFactory.GetScheduler(cancellationToken);
        await worker.Start(cancellationToken);

        // Scheduled before the hold, because scheduling it during the hold would wait for
        // the same lock. Due 1.5 s from now; the hold starts 0.5 s before that.
        var unrelatedJob = OperationsSpikeDatabase.CountingJob("unrelated", disallowConcurrentExecution: true);
        var unrelatedDueAt = DateTimeOffset.UtcNow.AddMilliseconds(1500);
        await web.ScheduleJob(
            unrelatedJob,
            OperationsSpikeDatabase.OneShot(unrelatedJob, "unrelated-trigger", unrelatedDueAt),
            cancellationToken: cancellationToken);
        var untilHold = unrelatedDueAt - TimeSpan.FromMilliseconds(500) - DateTimeOffset.UtcNow;
        if (untilHold > TimeSpan.Zero)
        {
            await Task.Delay(untilHold, cancellationToken);
        }

        DateTimeOffset lockedAt;
        DateTimeOffset commitRequestedAt;
        DateTimeOffset committedAt;
        await using (var context = OperationsSpikeDatabase.CreateContext(fixture.TargetWebConnectionString))
        {
            await using var efTransaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var business = OperationsSpikeDatabase.NewJob("spike.lock");
            context.Jobs.Add(business);
            await context.SaveChangesAsync(cancellationToken);
            var heldJob = OperationsSpikeDatabase.CountingJob("held");
            using (web.EnlistTransaction(efTransaction.GetDbTransaction()))
            {
                await web.ScheduleJob(
                    heldJob,
                    OperationsSpikeDatabase.OneShot(heldJob, $"held-{business.Id}", DateTimeOffset.UtcNow.AddHours(1)),
                    cancellationToken: cancellationToken);
                lockedAt = DateTimeOffset.UtcNow;
                var hold = Stopwatch.StartNew();
                await Task.Delay(Hold, cancellationToken);
                commitRequestedAt = DateTimeOffset.UtcNow;
                await efTransaction.CommitAsync(cancellationToken);
                committedAt = DateTimeOffset.UtcNow;
                output.WriteLine($"enlisted transaction held {hold.ElapsedMilliseconds} ms after scheduling");
            }
        }

        // The check means something only if the trigger fell due during the hold.
        Assert.True(
            lockedAt < unrelatedDueAt,
            $"The hold began at {lockedAt:O}, after the unrelated trigger was due at {unrelatedDueAt:O}.");

        await probe.WaitForAsync(
            static items => items.Any(static item => item.TriggerName == "unrelated-trigger"),
            TimeSpan.FromSeconds(15),
            cancellationToken);
        await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        var events = probe.Events;
        var ran = Assert.Single(events, static item => item.TriggerName == "unrelated-trigger");
        Assert.Equal("worker-lock", ran.InstanceId);

        var lateness = ran.ObservedAtUtc - unrelatedDueAt;
        var afterCommit = ran.ObservedAtUtc - committedAt;
        output.WriteLine(
            $"unrelated trigger due {unrelatedDueAt:O}, hold from {lockedAt:O}, commit requested {commitRequestedAt:O}, " +
            $"committed {committedAt:O}, ran {ran.ObservedAtUtc:O}: {lateness.TotalMilliseconds:F0} ms late, " +
            $"{afterCommit.TotalMilliseconds:F0} ms after the commit");

        // It waited for the held transaction: it ran no earlier than the commit was sent.
        Assert.True(
            ran.ObservedAtUtc >= commitRequestedAt,
            $"The unrelated trigger ran at {ran.ObservedAtUtc:O}, before the commit was requested at {commitRequestedAt:O}.");

        // And no longer than one bounded acquisition round after it.
        Assert.True(
            ran.ObservedAtUtc <= committedAt + AfterCommitBound,
            $"The unrelated trigger ran {afterCommit.TotalMilliseconds:F0} ms after the commit.");
        Assert.DoesNotContain(events, static item => item.TriggerName.StartsWith("held-", StringComparison.Ordinal));
        await worker.Shutdown(true, cancellationToken);
    }

    /// <summary>The trigger, the job detail, and the business row, as another session sees them.</summary>
    private async Task<long> CountStoredAsync(string triggerName, long jobId, CancellationToken cancellationToken)
    {
        return await OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.TargetAdminConnectionString,
            """
            SELECT (SELECT count(*) FROM grimoire_operations.qrtz_triggers
                    WHERE sched_name = 'grimoire' AND trigger_name = @trigger)
                 + (SELECT count(*) FROM grimoire_operations.qrtz_job_details
                    WHERE sched_name = 'grimoire' AND job_name = 'queue-enlist')
                 + (SELECT count(*) FROM grimoire_operations.jobs WHERE id = @job)
            """,
            cancellationToken,
            ("trigger", triggerName),
            ("job", jobId));
    }
}
