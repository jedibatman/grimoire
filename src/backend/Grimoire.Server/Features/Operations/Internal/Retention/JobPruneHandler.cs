using System.Data;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Operations.Internal.Retention;

/// <summary>The prune job's arguments: none.</summary>
internal sealed record JobPruneArgs;

/// <summary>
/// The Operations-owned daily prune (design Decision 6): deletes every final job that finished
/// more than seven days ago, partitioned on <c>global</c> so at most one runs at a time, and
/// completes on the same transaction as the delete.
/// </summary>
internal sealed class JobPruneHandler(
    OperationsContexts contexts,
    TimeProvider time,
    ILoggerFactory loggers) : IJobHandler<JobPruneArgs>
{
    public const string Kind = "operations.prune";
    public const string Queue = "operations";
    public const string ScheduleName = "daily-prune";
    public const string Cron = "0 30 0 * * ?";
    public const string UniqueKey = "global";

    public static readonly TimeSpan Retention = TimeSpan.FromDays(7);

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    public async Task HandleAsync(JobExecution<JobPruneArgs> execution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);

        var cutoff = time.GetUtcNow() - Retention;
        await using var context = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var deleted = await context.Database.ExecuteSqlAsync($"""
            DELETE FROM grimoire_operations.jobs
            WHERE state IN ('completed', 'cancelled', 'discarded')
              AND COALESCE(completed_at, cancelled_at, discarded_at) < {cutoff}
            """, cancellationToken);
        await execution.CompleteAsync(transaction.GetDbTransaction(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        TargetDiagnosticEvents.JobsPruned(_events, execution.JobId, deleted);
    }
}
