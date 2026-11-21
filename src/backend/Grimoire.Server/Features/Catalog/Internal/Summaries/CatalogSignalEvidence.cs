using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// One refresh signal evaluation as the console shows it (Phoenix
/// <c>summarize_catalog_signal_evaluation/2</c>), with its linked snapshot job's summary when
/// that job still exists.
/// </summary>
internal sealed record CatalogSignalEvidence(
    Guid Id,
    string Decision,
    IReadOnlyList<string> SignalKeys,
    string ReasonSummary,
    string? ErrorSummary,
    DateTimeOffset? ObservedBulkUpdatedAt,
    long? ObservedBulkSize,
    DateTimeOffset? ObservedSetsUpdatedAt,
    IReadOnlyList<string> ObservedSetCodes,
    long? SnapshotJobId,
    CatalogRefreshJobSummary? SnapshotJob,
    DateTimeOffset EvaluatedAt,
    DateTimeOffset InsertedAt);

/// <summary>The console's smart-signal evidence source.</summary>
internal interface ICatalogSignalEvidenceReader
{
    Task<IReadOnlyList<CatalogSignalEvidence>> ListRecentAsync(int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Phoenix <c>list_recent_catalog_signal_evaluation_summaries/1</c>: the newest evaluations by
/// <c>evaluated_at DESC</c> then <c>inserted_at DESC</c>, each with its snapshot job (only a
/// <c>catalog.refresh</c> job) and that job's import.
/// </summary>
internal sealed class CatalogSignalEvidenceReader(
    IDbContextFactory<CatalogDbContext> contexts,
    IJobReader jobs,
    CatalogRefreshJobSummaries summaries) : ICatalogSignalEvidenceReader
{
    public async Task<IReadOnlyList<CatalogSignalEvidence>> ListRecentAsync(int limit, CancellationToken cancellationToken)
    {
        List<CatalogRefreshSignalEvaluationRow> evaluations;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            evaluations = await context.RefreshSignalEvaluations.AsNoTracking()
                .OrderByDescending(evaluation => evaluation.EvaluatedAt)
                .ThenByDescending(evaluation => evaluation.InsertedAt)
                .ThenByDescending(evaluation => evaluation.Id)
                .Take(limit)
                .ToListAsync(cancellationToken);
        }

        var snapshotJobs = new List<JobSummary>();
        foreach (var jobId in evaluations.Select(static evaluation => evaluation.TargetSnapshotJobId).OfType<long>().Distinct())
        {
            if (await jobs.GetAsync(jobId, cancellationToken) is { Kind: CatalogJobKinds.RefreshKind } job)
            {
                snapshotJobs.Add(job);
            }
        }

        var snapshotSummaries = (await summaries.SummarizeAsync(snapshotJobs, cancellationToken)).ToDictionary(static summary => summary.Id);
        return
        [
            .. evaluations.Select(evaluation => new CatalogSignalEvidence(
                evaluation.Id,
                evaluation.Decision,
                evaluation.SignalKeys,
                evaluation.ReasonSummary,
                evaluation.ErrorSummary,
                CatalogFreshness.Utc(evaluation.ObservedBulkUpdatedAt),
                evaluation.ObservedBulkSize,
                CatalogFreshness.Utc(evaluation.ObservedSetsUpdatedAt),
                evaluation.ObservedSetCodes,
                evaluation.TargetSnapshotJobId,
                evaluation.TargetSnapshotJobId is { } id ? snapshotSummaries.GetValueOrDefault(id) : null,
                CatalogFreshness.Utc(evaluation.EvaluatedAt)!.Value,
                CatalogFreshness.Utc(evaluation.InsertedAt)!.Value))
        ];
    }
}
