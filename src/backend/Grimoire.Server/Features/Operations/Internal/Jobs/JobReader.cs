using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>
/// Job summaries from <c>grimoire_operations.jobs</c>, with a redacted kind's arguments and
/// partition key masked.
/// </summary>
internal sealed class JobReader(OperationsContexts contexts, JobKindCatalog catalog) : IJobReader
{
    public async Task<JobSummary?> GetAsync(long jobId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateAsync(cancellationToken);
        var row = await context.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);
        return row is null ? null : JobRows.ToSummary(row, catalog);
    }

    public async Task<IReadOnlyList<JobSummary>> ListAsync(JobListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = await contexts.CreateAsync(cancellationToken);
        var jobs = context.Jobs.AsNoTracking();
        if (query.Queue is { } queue)
        {
            jobs = jobs.Where(job => job.Queue == queue);
        }

        if (query.State is { } state)
        {
            jobs = jobs.Where(job => job.State == state);
        }

        if (query.Kinds is { } kinds)
        {
            var list = kinds.ToList();
            jobs = jobs.Where(job => list.Contains(job.Kind));
        }

        var limit = Math.Clamp(query.Limit, 1, JobListQuery.MaxLimit);
        var rows = await jobs
            .OrderByDescending(job => job.InsertedAt)
            .ThenByDescending(job => job.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => JobRows.ToSummary(row, catalog))];
    }

    public async Task<int> CountAsync(string kind, string state, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(kind);
        ArgumentException.ThrowIfNullOrEmpty(state);

        await using var context = await contexts.CreateAsync(cancellationToken);
        return await context.Jobs.AsNoTracking()
            .CountAsync(job => job.Kind == kind && job.State == state, cancellationToken);
    }
}
