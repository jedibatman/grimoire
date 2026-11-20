using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>What a failure write did to the job.</summary>
internal enum FailureOutcome
{
    /// <summary>The job is <c>retryable</c>, and the next attempt's trigger is scheduled.</summary>
    Retried,

    /// <summary>The job used its last attempt and is <c>discarded</c>.</summary>
    Discarded,

    /// <summary>The job was no longer <c>executing</c> at the attempt; nothing changed.</summary>
    Lost
}

/// <summary>
/// The attempt-guarded job writes of design Decision 6: the claim that stores the fire
/// instance id, and the final writes, each requiring the row to be <c>executing</c> at the
/// trigger's attempt. A standalone final write (one outside a handler's business transaction)
/// retries transient database errors up to three times; a failure that schedules the next
/// attempt does so as its transaction's last statement, after the row lock.
/// </summary>
internal sealed class JobAttemptWriter(
    OperationsContexts contexts,
    OperationsScheduler scheduler,
    TimeProvider time,
    IOperationsFaults faults,
    ILoggerFactory loggers)
{
    /// <summary>The waits before each retry of a standalone final write.</summary>
    public static readonly TimeSpan[] TransientRetryDelays =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    /// <summary>
    /// Claims attempt <paramref name="attempt"/>: only from <c>available</c>, <c>scheduled</c>, or
    /// <c>retryable</c>, and only when the stored attempt is one less. <c>null</c> when nothing changed.
    /// </summary>
    public async Task<OperationsJob?> TryClaimAsync(
        long jobId,
        int attempt,
        string instanceId,
        string fireInstanceId,
        CancellationToken cancellationToken)
    {
        var previous = attempt - 1;
        var now = time.GetUtcNow();
        await using var context = await contexts.CreateAsync(cancellationToken);
        var rows = await context.Jobs
            .FromSql($"""
                UPDATE grimoire_operations.jobs
                SET state = 'executing',
                    attempt = attempt + 1,
                    attempted_at = {now},
                    attempted_by = {instanceId},
                    fire_instance_id = {fireInstanceId}
                WHERE id = {jobId}
                  AND state IN ('available', 'scheduled', 'retryable')
                  AND attempt = {previous}
                RETURNING *
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>The row as it is now, or <c>null</c>.</summary>
    public async Task<OperationsJob?> ReadAsync(long jobId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateAsync(cancellationToken);
        return await context.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
    }

    /// <summary>
    /// Completes the attempt on the handler's business transaction. Changing no row throws
    /// <see cref="JobAttemptLostException"/>, so that transaction rolls back.
    /// </summary>
    public async Task CompleteInTransactionAsync(
        JobAttemptIdentity attempt,
        DbTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.JoinAsync(transaction, cancellationToken);
        if (await CompleteAsync(context, attempt, cancellationToken) == 0)
        {
            throw new JobAttemptLostException();
        }
    }

    /// <summary>Completes the attempt in its own transaction; <c>false</c> when the attempt was lost.</summary>
    public Task<bool> CompleteStandaloneAsync(JobAttemptIdentity attempt, CancellationToken cancellationToken)
    {
        return WithTransientRetriesAsync(attempt.JobId, attempt.Attempt, async () =>
        {
            await using var context = await contexts.CreateAsync(cancellationToken);
            return await CompleteAsync(context, attempt, cancellationToken) == 1;
        }, cancellationToken);
    }

    /// <summary>
    /// Records a failed attempt in its own transaction: the bounded error, then
    /// <c>retryable</c> with the next attempt scheduled after the backoff, or
    /// <c>discarded</c> after the last attempt.
    /// </summary>
    public Task<FailureOutcome> FailStandaloneAsync(
        JobAttemptIdentity attempt,
        string error,
        CancellationToken cancellationToken)
    {
        return WithTransientRetriesAsync(attempt.JobId, attempt.Attempt, async () =>
        {
            await using var context = await contexts.CreateAsync(cancellationToken);
            await using var transaction = await context.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);
            var (outcome, enlistment) = await FailAsync(
                context,
                transaction.GetDbTransaction(),
                attempt.JobId,
                attempt.Attempt,
                error,
                cancellationToken);
            using (enlistment)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return outcome;
        }, cancellationToken);
    }

    /// <summary>
    /// The failure write on an open transaction whose caller already holds, or now takes, the
    /// row lock. When the job is retried, the next attempt's trigger is scheduled as the
    /// transaction's last statement; the caller commits, then disposes the enlistment.
    /// </summary>
    public async Task<(FailureOutcome Outcome, IDisposable? Enlistment)> FailAsync(
        OperationsDbContext context,
        DbTransaction transaction,
        long jobId,
        int attempt,
        string error,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var next = now + JobBackoff.After(attempt);
        var bounded = JobRows.Bound(error);
        var rows = await context.Jobs
            .FromSql($"""
                UPDATE grimoire_operations.jobs
                SET state = CASE WHEN attempt < max_attempts THEN 'retryable' ELSE 'discarded' END,
                    scheduled_at = CASE WHEN attempt < max_attempts THEN {next} ELSE scheduled_at END,
                    discarded_at = CASE WHEN attempt < max_attempts THEN NULL ELSE {now} END,
                    errors = errors || jsonb_build_array(jsonb_build_object(
                        'attempt', attempt, 'at', {now}, 'error', {bounded}::text))
                WHERE id = {jobId} AND state = 'executing' AND attempt = {attempt}
                RETURNING *
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return (FailureOutcome.Lost, null);
        }

        var row = rows[0];
        if (row.State == JobStates.Discarded)
        {
            return (FailureOutcome.Discarded, null);
        }

        await faults.AtAsync(OperationsFaultPoint.BeforeRetrySchedule, jobId, cancellationToken);
        var enlistment = await scheduler.ScheduleEnlistedAsync(
            transaction,
            OperationsJobKeys.AttemptTrigger(time, row.Queue, row.Id, row.Attempt + 1, row.ScheduledAt),
            TriggerConflict.Replace,
            cancellationToken);
        return (FailureOutcome.Retried, enlistment);
    }

    /// <summary>
    /// Cancels the claimed job for malformed arguments or an unknown argument version,
    /// recording the reason in its errors, with no domain audit.
    /// </summary>
    public Task<bool> CancelForArgumentsStandaloneAsync(
        JobAttemptIdentity attempt,
        string error,
        CancellationToken cancellationToken)
    {
        var bounded = JobRows.Bound(error);
        return WithTransientRetriesAsync(attempt.JobId, attempt.Attempt, async () =>
        {
            var now = time.GetUtcNow();
            await using var context = await contexts.CreateAsync(cancellationToken);
            var changed = await context.Database.ExecuteSqlAsync($"""
                UPDATE grimoire_operations.jobs
                SET state = 'cancelled',
                    cancelled_at = {now},
                    errors = errors || jsonb_build_array(jsonb_build_object(
                        'attempt', attempt, 'at', {now}, 'error', {bounded}::text))
                WHERE id = {attempt.JobId} AND state = 'executing' AND attempt = {attempt.Attempt}
                """, cancellationToken);
            return changed == 1;
        }, cancellationToken);
    }

    private async Task<int> CompleteAsync(
        OperationsDbContext context,
        JobAttemptIdentity attempt,
        CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        return await context.Database.ExecuteSqlAsync($"""
            UPDATE grimoire_operations.jobs
            SET state = 'completed', completed_at = {now}
            WHERE id = {attempt.JobId} AND state = 'executing' AND attempt = {attempt.Attempt}
            """, cancellationToken);
    }

    private async Task<T> WithTransientRetriesAsync<T>(
        long jobId,
        int attempt,
        Func<Task<T>> write,
        CancellationToken cancellationToken)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                await faults.AtAsync(OperationsFaultPoint.BeforeStandaloneFinalWrite, jobId, cancellationToken);
                return await write();
            }
            catch (Exception exception) when (retry < TransientRetryDelays.Length && OperationsTransientErrors.IsTransient(exception))
            {
                await Task.Delay(TransientRetryDelays[retry], time, cancellationToken);
            }
            catch (Exception exception) when (OperationsTransientErrors.IsTransient(exception))
            {
                TargetDiagnosticEvents.JobFinalWriteFailed(_events, jobId, attempt, retry);
                throw;
            }
        }
    }
}

/// <summary>
/// The database errors worth retrying: a transient Npgsql error or a timeout, anywhere in the
/// exception chain (Quartz.NET wraps its store's errors).
/// </summary>
internal static class OperationsTransientErrors
{
    public static bool IsTransient(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is NpgsqlException { IsTransient: true } or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// Oban's default backoff (design Decision 6): <c>15 + 2^attempt</c> seconds after the failed
/// attempt, plus up to 10% added random jitter.
/// </summary>
internal static class JobBackoff
{
    public const double MaxJitter = 0.10;

    public static TimeSpan After(int attempt)
    {
        var seconds = 15 + Math.Pow(2, Math.Clamp(attempt, 0, 30));
        return TimeSpan.FromSeconds(seconds * (1 + (Random.Shared.NextDouble() * MaxJitter)));
    }

    /// <summary>The backoff without jitter, the lower bound of <see cref="After"/>.</summary>
    public static TimeSpan Base(int attempt) => TimeSpan.FromSeconds(15 + Math.Pow(2, attempt));
}
