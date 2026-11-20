using System.Data;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>
/// Administrator recovery (design Decision 6): each action locks the job row first, re-checks
/// eligibility under that lock, and changes the trigger as the transaction's last statement,
/// so the row lock is always taken before Quartz's <c>TRIGGER_ACCESS</c> lock.
/// </summary>
internal sealed class JobRecovery(
    OperationsContexts contexts,
    OperationsScheduler scheduler,
    JobKindCatalog kinds,
    TimeProvider time,
    ILoggerFactory loggers) : IJobRecovery
{
    public const string StaleError = "stale: executing past the administrator stale threshold";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    public Task<JobRecoveryResult> RetryAsync(long jobId, string actor, CancellationToken cancellationToken)
    {
        return ActAsync(jobId, actor, "retry", async (context, transaction, row) =>
        {
            if (row.State is not (JobStates.Retryable or JobStates.Discarded))
            {
                return (false, null);
            }

            var now = time.GetUtcNow();
            await context.Database.ExecuteSqlAsync($"""
                UPDATE grimoire_operations.jobs
                SET state = 'available',
                    max_attempts = GREATEST(max_attempts, attempt + 1),
                    discarded_at = NULL,
                    scheduled_at = {now}
                WHERE id = {row.Id}
                """, cancellationToken);
            var enlistment = await scheduler.ScheduleEnlistedAsync(
                transaction,
                OperationsJobKeys.AttemptTrigger(time, row.Queue, row.Id, row.Attempt + 1, now),
                TriggerConflict.Replace,
                cancellationToken);
            return (true, enlistment);
        }, cancellationToken);
    }

    public Task<JobRecoveryResult> CancelAsync(long jobId, string actor, CancellationToken cancellationToken)
    {
        return ActAsync(jobId, actor, "cancel", async (context, transaction, row) =>
        {
            if (row.State is not (JobStates.Available or JobStates.Scheduled))
            {
                return (false, null);
            }

            var now = time.GetUtcNow();
            await context.Database.ExecuteSqlAsync($"""
                UPDATE grimoire_operations.jobs
                SET state = 'cancelled', cancelled_at = {now}
                WHERE id = {row.Id}
                """, cancellationToken);
            var enlistment = await scheduler.UnscheduleEnlistedAsync(
                transaction,
                OperationsJobKeys.Attempt(row.Id, row.Attempt + 1),
                cancellationToken);
            return (true, enlistment);
        }, cancellationToken);
    }

    public async Task<IReadOnlyList<JobSummary>> DiscardStaleAsync(
        TimeSpan executingLongerThan,
        CancellationToken cancellationToken)
    {
        var recoverable = kinds.AdministratorRecoverableKinds.ToList();
        if (recoverable.Count == 0)
        {
            return [];
        }

        var now = time.GetUtcNow();
        var cutoff = now - executingLongerThan;
        await using var context = await contexts.CreateAsync(cancellationToken);
        var rows = await context.Jobs
            .FromSql($"""
                UPDATE grimoire_operations.jobs
                SET state = 'discarded',
                    discarded_at = {now},
                    errors = errors || jsonb_build_array(jsonb_build_object(
                        'attempt', attempt, 'at', {now}, 'error', {StaleError}::text))
                WHERE state = 'executing'
                  AND kind = ANY({recoverable})
                  AND attempted_at < {cutoff}
                RETURNING *
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        TargetDiagnosticEvents.StaleJobsDiscarded(_events, rows.Count);
        return [.. rows.Select(JobRows.ToSummary)];
    }

    private async Task<JobRecoveryResult> ActAsync(
        long jobId,
        string actor,
        string action,
        Func<OperationsDbContext, System.Data.Common.DbTransaction, OperationsJob, Task<(bool Changed, IDisposable? Enlistment)>> apply,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        await using var context = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var row = await JobRows.LockAsync(context, jobId, cancellationToken);
        if (row is null || !kinds.AdministratorRecoverableKinds.Contains(row.Kind, StringComparer.Ordinal))
        {
            await transaction.RollbackAsync(cancellationToken);
            TargetDiagnosticEvents.JobAdministratorAction(_events, jobId, action, actor, "not_found");
            return new JobRecoveryResult(JobRecoveryOutcome.NotFound, null);
        }

        var (changed, enlistment) = await apply(context, transaction.GetDbTransaction(), row);
        if (!changed)
        {
            await transaction.RollbackAsync(cancellationToken);
            TargetDiagnosticEvents.JobAdministratorAction(_events, jobId, action, actor, "ineligible");
            return new JobRecoveryResult(JobRecoveryOutcome.Ineligible, JobRows.ToSummary(row));
        }

        using (enlistment)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        TargetDiagnosticEvents.JobAdministratorAction(_events, jobId, action, actor, "succeeded");
        var current = await context.Jobs.AsNoTracking().SingleAsync(job => job.Id == jobId, cancellationToken);
        return new JobRecoveryResult(JobRecoveryOutcome.Succeeded, JobRows.ToSummary(current));
    }
}
