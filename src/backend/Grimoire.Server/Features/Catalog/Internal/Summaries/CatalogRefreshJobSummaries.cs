using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// Catalog and pricing refresh job summaries, ported from Phoenix <c>Operations</c>
/// (<c>get_refresh_job_summary/1</c>, <c>list_recent_job_summaries/1</c>,
/// <c>list_recent_pricing_job_summaries/1</c>, and the refresh-health counts). Jobs come from
/// <see cref="IJobReader"/>; each links its audit by <c>target_job_id</c>, the latest by
/// <c>inserted_at</c>, as Phoenix's <c>imports_by_job_id/1</c> does.
/// </summary>
internal sealed class CatalogRefreshJobSummaries(IJobReader jobs, IDbContextFactory<CatalogDbContext> contexts)
{
    /// <summary>The kinds these summaries describe.</summary>
    public static IReadOnlyList<string> RefreshKinds { get; } = [CatalogJobKinds.RefreshKind, CatalogJobKinds.PricingRefreshKind];

    /// <summary>A catalog or pricing refresh job, or <see langword="null"/> when missing or of any other kind.</summary>
    public async Task<CatalogRefreshJobSummary?> GetAsync(long jobId, CancellationToken cancellationToken)
    {
        var job = await jobs.GetAsync(jobId, cancellationToken);
        if (job is null || !RefreshKinds.Contains(job.Kind, StringComparer.Ordinal))
        {
            return null;
        }

        return (await SummarizeAsync([job], cancellationToken))[0];
    }

    /// <summary>The newest jobs of <paramref name="kind"/>, newest first.</summary>
    public async Task<IReadOnlyList<CatalogRefreshJobSummary>> ListRecentAsync(
        string kind,
        int limit,
        CancellationToken cancellationToken)
    {
        var recent = await jobs.ListAsync(new JobListQuery(Kinds: [kind], Limit: limit), cancellationToken);
        return await SummarizeAsync(recent, cancellationToken);
    }

    /// <summary>
    /// Phoenix <c>list_open_failure_summaries/2</c>: the newest <c>retryable</c> or
    /// <c>discarded</c> jobs of <paramref name="kind"/>.
    /// </summary>
    public async Task<IReadOnlyList<CatalogRefreshJobSummary>> ListOpenFailuresAsync(
        string kind,
        int limit,
        CancellationToken cancellationToken)
    {
        var retryable = await jobs.ListAsync(new JobListQuery(State: JobStates.Retryable, Kinds: [kind], Limit: limit), cancellationToken);
        var discarded = await jobs.ListAsync(new JobListQuery(State: JobStates.Discarded, Kinds: [kind], Limit: limit), cancellationToken);
        var newest = retryable
            .Concat(discarded)
            .OrderByDescending(static job => job.InsertedAt)
            .ThenByDescending(static job => job.Id)
            .Take(limit)
            .ToList();
        return await SummarizeAsync(newest, cancellationToken);
    }

    /// <summary>
    /// The number of jobs of <paramref name="kind"/> in <paramref name="state"/>, uncapped
    /// (<see cref="IJobReader.CountAsync"/>).
    /// </summary>
    public Task<int> CountAsync(string kind, string state, CancellationToken cancellationToken) =>
        jobs.CountAsync(kind, state, cancellationToken);

    /// <summary>Links each job to its latest audit and builds its summary, keeping the order.</summary>
    public async Task<IReadOnlyList<CatalogRefreshJobSummary>> SummarizeAsync(
        IReadOnlyList<JobSummary> summaries,
        CancellationToken cancellationToken)
    {
        if (summaries.Count == 0)
        {
            return [];
        }

        var refreshIds = summaries.Where(static job => job.Kind == CatalogJobKinds.RefreshKind).Select(static job => (long?)job.Id).ToList();
        var pricingIds = summaries.Where(static job => job.Kind == CatalogJobKinds.PricingRefreshKind).Select(static job => (long?)job.Id).ToList();

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var imports = refreshIds.Count == 0
            ? []
            : await context.Imports.AsNoTracking()
                .Where(import => refreshIds.Contains(import.TargetJobId))
                .OrderByDescending(import => import.InsertedAt)
                .ThenByDescending(import => import.Id)
                .ToListAsync(cancellationToken);
        var refreshes = pricingIds.Count == 0
            ? []
            : await context.PricingRefreshes.AsNoTracking()
                .Where(refresh => pricingIds.Contains(refresh.TargetJobId))
                .OrderByDescending(refresh => refresh.InsertedAt)
                .ThenByDescending(refresh => refresh.Id)
                .ToListAsync(cancellationToken);

        var importsByJob = new Dictionary<long, CatalogImportRow>();
        foreach (var import in imports)
        {
            importsByJob.TryAdd(import.TargetJobId!.Value, import);
        }

        var refreshesByJob = new Dictionary<long, CatalogPricingRefreshRow>();
        foreach (var refresh in refreshes)
        {
            refreshesByJob.TryAdd(refresh.TargetJobId!.Value, refresh);
        }

        return
        [
            .. summaries.Select(job => CatalogRefreshJobSummary.From(
                job,
                job.Kind == CatalogJobKinds.RefreshKind ? importsByJob.GetValueOrDefault(job.Id) : null,
                job.Kind == CatalogJobKinds.PricingRefreshKind ? refreshesByJob.GetValueOrDefault(job.Id) : null))
        ];
    }
}
