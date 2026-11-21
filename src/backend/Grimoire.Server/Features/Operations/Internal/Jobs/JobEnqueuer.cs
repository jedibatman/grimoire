using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>
/// Atomic intent (design Decision 6). On the caller's <c>READ COMMITTED</c> transaction, the
/// insert's conflict target repeats the partition index's state predicate; when it returns no
/// row, the existing incomplete job is selected, and because that job can finish between the
/// two statements, insert-then-select repeats for at most three rounds. A caller's
/// before-schedule writes run once the job is known. Only a new job gets a trigger, scheduled
/// through enlistment as the transaction's last statement.
/// </summary>
internal sealed class JobEnqueuer(
    OperationsContexts contexts,
    OperationsScheduler scheduler,
    JobKindCatalog kinds,
    IOperationsFaults faults,
    TimeProvider time,
    ILoggerFactory loggers) : IJobEnqueuer
{
    /// <summary>The insert-then-select rounds before an enqueue fails.</summary>
    public const int MaxRounds = 3;

    private const string NotReadCommitted = "A job is enqueued only on a transaction the server runs at READ COMMITTED.";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    public Task<JobEnqueueResult> EnqueueAsync<TArgs>(
        DbTransaction transaction,
        JobRequest<TArgs> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return EnqueueCoreAsync(
            transaction,
            request.Kind,
            JobArgsJson.Serialize(request.Args),
            request.UniqueKey,
            request.ScheduledAt,
            beforeSchedule: null,
            cancellationToken);
    }

    public Task<JobEnqueueResult> EnqueueAsync<TArgs>(
        DbTransaction transaction,
        JobRequest<TArgs> request,
        JobBeforeSchedule beforeSchedule,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(beforeSchedule);

        return EnqueueCoreAsync(
            transaction,
            request.Kind,
            JobArgsJson.Serialize(request.Args),
            request.UniqueKey,
            request.ScheduledAt,
            beforeSchedule,
            cancellationToken);
    }

    /// <summary>The enqueue with arguments already in their stored JSON form (the schedule enqueue job).</summary>
    public Task<JobEnqueueResult> EnqueueJsonAsync(
        DbTransaction transaction,
        string kind,
        string argsJson,
        string? uniqueKey,
        DateTimeOffset? scheduledAt,
        CancellationToken cancellationToken)
    {
        return EnqueueCoreAsync(transaction, kind, argsJson, uniqueKey, scheduledAt, beforeSchedule: null, cancellationToken);
    }

    private async Task<JobEnqueueResult> EnqueueCoreAsync(
        DbTransaction transaction,
        string kind,
        string argsJson,
        string? uniqueKey,
        DateTimeOffset? scheduledAt,
        JobBeforeSchedule? beforeSchedule,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        ArgumentException.ThrowIfNullOrWhiteSpace(argsJson);
        if (transaction.IsolationLevel is not (IsolationLevel.ReadCommitted or IsolationLevel.Unspecified))
        {
            throw new InvalidOperationException(NotReadCommitted);
        }

        var definition = kinds.Require(kind).Kind;
        await using var context = await contexts.JoinAsync(transaction, cancellationToken);

        // The reported level is not trusted: an unspecified begin, a SET TRANSACTION, or a
        // session default can leave the server at another level. The server's own setting decides.
        var isolation = await context.Database
            .SqlQuery<string>($"SELECT current_setting('transaction_isolation') AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (!string.Equals(isolation, "read committed", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(NotReadCommitted);
        }

        for (var round = 1; round <= MaxRounds; round++)
        {
            var now = time.GetUtcNow();
            var dueAt = scheduledAt is { } requested && requested > now ? requested : now;
            var state = dueAt > now ? JobStates.Scheduled : JobStates.Available;
            var inserted = await context.Jobs
                .FromSql($"""
                    INSERT INTO grimoire_operations.jobs
                        (kind, queue, args, args_version, state, attempt, max_attempts, unique_key,
                         errors, inserted_at, scheduled_at)
                    VALUES ({definition.Kind}, {definition.Queue}, {argsJson}::jsonb, {definition.ArgsVersion},
                            {state}, 0, {definition.MaxAttempts}, {uniqueKey},
                            '[]'::jsonb, {now}, {dueAt})
                    ON CONFLICT (queue, unique_key)
                        WHERE state IN ('available', 'scheduled', 'executing', 'retryable')
                        DO NOTHING
                    RETURNING *
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (inserted.Count == 1)
            {
                var job = inserted[0];
                if (beforeSchedule is not null)
                {
                    await beforeSchedule(JobRows.ToSummary(job), false, cancellationToken);
                }

                await faults.AtAsync(OperationsFaultPoint.BeforeEnqueueSchedule, job.Id, cancellationToken);
                var enlistment = await scheduler.ScheduleEnlistedAsync(
                    transaction,
                    OperationsJobKeys.AttemptTrigger(time, job.Queue, job.Id, 1, job.ScheduledAt),
                    TriggerConflict.Throw,
                    cancellationToken);
                try
                {
                    await faults.AtAsync(OperationsFaultPoint.AfterEnqueueSchedule, job.Id, cancellationToken);
                }
                catch
                {
                    enlistment.Dispose();
                    throw;
                }

                TargetDiagnosticEvents.JobEnqueued(_events, job.Id, job.Kind, job.Queue, conflict: false);
                return new JobEnqueueResult(JobRows.ToSummary(job), conflict: false, enlistment);
            }

            var existing = await context.Jobs
                .FromSql($"""
                    SELECT * FROM grimoire_operations.jobs
                    WHERE queue = {definition.Queue}
                      AND unique_key = {uniqueKey}
                      AND state IN ('available', 'scheduled', 'executing', 'retryable')
                    """)
                .AsNoTracking()
                .ToListAsync(cancellationToken);
            if (existing.Count == 1)
            {
                var job = existing[0];
                if (beforeSchedule is not null)
                {
                    await beforeSchedule(JobRows.ToSummary(job), true, cancellationToken);
                }

                TargetDiagnosticEvents.JobEnqueued(_events, job.Id, job.Kind, job.Queue, conflict: true);
                return new JobEnqueueResult(JobRows.ToSummary(job), conflict: true, enlistment: null);
            }
        }

        throw new InvalidOperationException(
            $"The enqueue found its partition neither free nor held after {MaxRounds} rounds.");
    }
}
