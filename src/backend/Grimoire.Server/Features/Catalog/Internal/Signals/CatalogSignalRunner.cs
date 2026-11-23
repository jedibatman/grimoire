using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Catalog.Internal.Signals;

/// <summary>
/// Persists one refresh signal evaluation (design Decision 9), ported from Phoenix
/// <c>run_mtg_catalog_refresh_signals/1</c>:
/// <list type="number">
/// <item>refuse, with event 1563 and no row, unless the catalog shape is current and writable;</item>
/// <item>evaluate outside any transaction; an evaluator that raises, or returns an invalid
/// result, becomes <c>failed</c> and enqueues nothing;</item>
/// <item>begin at <c>READ COMMITTED</c> and mark the job completed first, when a job runs it;</item>
/// <item><c>skip</c> or <c>failed</c>: insert the evaluation and commit;</item>
/// <item><c>queue</c>: enqueue <c>catalog.refresh {source_kind: snapshot, force: false}</c>
/// and insert the evaluation in the enqueue's before-schedule continuation, linked to the new
/// job (<c>queue</c>) or the partition's incomplete one (<c>reuse</c>, its arguments
/// unchanged), so the schedule stays the transaction's last statement; then commit.</item>
/// </list>
/// </summary>
internal sealed class CatalogSignalRunner(
    ICatalogSignalEvaluator evaluator,
    ICatalogObservationProbe observations,
    IDbContextFactory<CatalogDbContext> contexts,
    IJobEnqueuer enqueuer,
    TimeProvider time,
    ILogger<CatalogSignalRunner> logger)
{
    /// <summary>The route token of a signal refusal (event 1563).</summary>
    public const string SignalRoute = "catalog_signal";

    private readonly ILogger _logger = logger;

    /// <summary>
    /// Evaluates and persists. <paramref name="complete"/> is the job's
    /// <see cref="JobExecution{TArgs}.CompleteAsync"/>, run first on the final transaction.
    /// </summary>
    public async Task<CatalogRefreshSignalEvaluationRow> RunAsync(
        Func<DbTransaction, CancellationToken, Task>? complete,
        long? jobId,
        CancellationToken cancellationToken)
    {
        var timer = time.GetTimestamp();
        var now = ElixirDateTime.TruncateToSeconds(time.GetUtcNow());

        // Before the evaluator reads catalog_imports: a shape that is absent, incompatible, or
        // unverified is refused with no evaluation row. The attempt fails and retries on the
        // normal backoff; once discarded, the next daily fire evaluates again.
        CatalogImportRefusedException.ThrowUnlessWritable(_logger, SignalRoute, await observations.ObserveAsync(cancellationToken));

        CatalogSignalEvaluation evaluation;
        try
        {
            evaluation = await evaluator.EvaluateAsync(now, cancellationToken);
            if (evaluation?.Problem() is { } problem)
            {
                evaluation = CatalogSignalEvaluation.Failed(now, CatalogSignalEvaluation.InvalidResultReason, problem);
            }
            else if (evaluation is null)
            {
                evaluation = CatalogSignalEvaluation.Failed(now, CatalogSignalEvaluation.InvalidResultReason, "result must be a map");
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            evaluation = CatalogSignalEvaluation.Failed(now, CatalogSignalEvaluation.RaisedReason, exception.Message);
        }

        var row = ToRow(evaluation);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        context.Database.AutoSavepointsEnabled = false;
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var dbTransaction = transaction.GetDbTransaction();
        if (complete is not null)
        {
            await complete(dbTransaction, cancellationToken);
        }

        if (row.Decision == CatalogSignalDecisions.Queue)
        {
            var args = new CatalogRefreshJobArgs(CatalogAuditValues.SnapshotSourceKind);
            using var enqueued = await enqueuer.EnqueueAsync(
                dbTransaction,
                new JobRequest<CatalogRefreshJobArgs>(CatalogJobKinds.RefreshKind, args, CatalogJobKinds.RefreshUniqueKey(args)),
                async (job, conflict, token) =>
                {
                    row.Decision = conflict ? CatalogSignalDecisions.Reuse : CatalogSignalDecisions.Queue;
                    row.TargetSnapshotJobId = job.Id;
                    context.RefreshSignalEvaluations.Add(row);
                    await context.SaveChangesAsync(token);
                },
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        else
        {
            context.RefreshSignalEvaluations.Add(row);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        TargetDiagnosticEvents.CatalogSignalEvaluated(
            _logger,
            jobId,
            row.Id,
            row.Decision,
            row.SignalKeys.Length,
            row.ObservedSetCodes.Length,
            row.TargetSnapshotJobId,
            time.GetElapsedTime(timer).TotalMilliseconds);
        return row;
    }

    /// <summary>The bounded row (Phoenix <c>RefreshSignalEvaluation.changeset/2</c>).</summary>
    private CatalogRefreshSignalEvaluationRow ToRow(CatalogSignalEvaluation evaluation)
    {
        var now = CatalogAuditClock.UtcSeconds(time);
        return new CatalogRefreshSignalEvaluationRow
        {
            Id = Guid.NewGuid(),
            Decision = evaluation.Decision!,
            SignalKeys = CatalogSignalText.NormalizeSignalKeys(evaluation.SignalKeys),
            ReasonSummary = CatalogSignalText.BoundReason(evaluation.ReasonSummary)!,
            ErrorSummary = CatalogSignalText.BoundError(evaluation.ErrorSummary),
            ObservedBulkUpdatedAt = Column(evaluation.ObservedBulkUpdatedAt),
            ObservedBulkSize = evaluation.ObservedBulkSize,
            ObservedSetsUpdatedAt = Column(evaluation.ObservedSetsUpdatedAt),
            ObservedSetCodes = CatalogSignalText.NormalizeSetCodes(evaluation.ObservedSetCodes),
            EvaluatedAt = CatalogAuditClock.UtcSeconds(evaluation.EvaluatedAt!.Value),
            InsertedAt = now,
            UpdatedAt = now
        };
    }

    private static DateTime? Column(DateTimeOffset? value) =>
        value is { } instant ? CatalogAuditClock.UtcSeconds(instant) : null;
}
