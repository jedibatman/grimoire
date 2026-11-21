using System.Data;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>What one stale scan changed.</summary>
internal sealed record CatalogStaleScanResult(
    IReadOnlyList<JobSummary> DiscardedJobs,
    int FailedImports,
    int FailedPricingRefreshes);

/// <summary>
/// The console's best-effort stale scan (design Decision 6), ported from Phoenix
/// <c>discard_stale_refresh_jobs/1</c>: <see cref="IJobRecovery.DiscardStaleAsync"/> discards
/// every catalog and pricing refresh job <c>executing</c> for more than
/// <see cref="StaleAfter"/> and commits; only then, in a separate transaction, exactly one
/// statement per audit table fails the <c>started</c> audits linked to those jobs, with the
/// job's stale error as the summary. The two never wait on each other in opposite order.
/// Because the discard commits first, a scan that stops between the two would strand those
/// audits as <c>started</c>, so every scan also fails the <c>started</c> audits linked to
/// any job that is still <c>discarded</c> with the stale error as its last error.
/// </summary>
internal sealed class CatalogStaleRefreshScan(
    IJobRecovery recovery,
    IJobReader jobs,
    IDbContextFactory<CatalogDbContext> contexts,
    TimeProvider time,
    ILogger<CatalogStaleRefreshScan> logger)
{
    /// <summary>Phoenix <c>@stale_executing_refresh_after_seconds</c>: two hours.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);

    private const string FailImportsSql = """
        UPDATE public.catalog_imports AS i
        SET status = 'failed', finished_at = @now, error_summary = s.message, updated_at = @now
        FROM ROWS FROM (pg_catalog.unnest(@jobIds), pg_catalog.unnest(@messages)) AS s(job_id, message)
        WHERE i.target_job_id = s.job_id AND i.status = 'started'
        """;

    private const string FailPricingRefreshesSql = """
        UPDATE public.catalog_pricing_refreshes AS r
        SET status = 'failed', finished_at = @now, error_summary = s.message, updated_at = @now
        FROM ROWS FROM (pg_catalog.unnest(@jobIds), pg_catalog.unnest(@messages)) AS s(job_id, message)
        WHERE r.target_job_id = s.job_id AND r.status = 'started'
        """;

    private readonly ILogger _logger = logger;

    public async Task<CatalogStaleScanResult> RunAsync(CancellationToken cancellationToken)
    {
        var discarded = await recovery.DiscardStaleAsync(StaleAfter, cancellationToken);
        var stale = await StaleJobsWithStartedAuditsAsync(discarded, cancellationToken);
        if (stale.Count == 0)
        {
            return new CatalogStaleScanResult(discarded, 0, 0);
        }

        var now = CatalogAuditClock.UtcSeconds(time);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var imports = await FailAsync(context, FailImportsSql, stale, CatalogJobKinds.RefreshKind, now, cancellationToken);
        var pricing = await FailAsync(context, FailPricingRefreshesSql, stale, CatalogJobKinds.PricingRefreshKind, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        TargetDiagnosticEvents.CatalogStaleAuditsFailed(_logger, discarded.Count, imports, pricing);
        return new CatalogStaleScanResult(discarded, imports, pricing);
    }

    /// <summary>
    /// The jobs whose <c>started</c> audits this scan fails: each job linked from a
    /// <c>started</c> import or pricing audit that is <c>discarded</c> with
    /// <see cref="JobRecoveryErrors.Stale"/> as its last error, whether this scan or an
    /// earlier one discarded it. Linked jobs are few (job rows are pruned after seven days).
    /// </summary>
    private async Task<IReadOnlyList<JobSummary>> StaleJobsWithStartedAuditsAsync(
        IReadOnlyList<JobSummary> discarded,
        CancellationToken cancellationToken)
    {
        List<long> linked;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            var imports = await context.Imports.AsNoTracking()
                .Where(static row => row.Status == CatalogAuditStatuses.Started && row.TargetJobId != null)
                .Select(static row => row.TargetJobId!.Value)
                .ToListAsync(cancellationToken);
            var pricing = await context.PricingRefreshes.AsNoTracking()
                .Where(static row => row.Status == CatalogAuditStatuses.Started && row.TargetJobId != null)
                .Select(static row => row.TargetJobId!.Value)
                .ToListAsync(cancellationToken);
            linked = [.. imports.Concat(pricing).Distinct().Order()];
        }

        var known = discarded.ToDictionary(static job => job.Id);
        var stale = new List<JobSummary>();
        foreach (var id in linked)
        {
            var job = known.GetValueOrDefault(id) ?? await jobs.GetAsync(id, cancellationToken);
            if (job is { State: JobStates.Discarded } &&
                job.Errors.Count > 0 &&
                string.Equals(job.Errors[^1].Error, JobRecoveryErrors.Stale, StringComparison.Ordinal))
            {
                stale.Add(job);
            }
        }

        return stale;
    }

    private static Task<int> FailAsync(
        CatalogDbContext context,
        string sql,
        IReadOnlyList<JobSummary> discarded,
        string kind,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var jobs = discarded.Where(job => job.Kind == kind).ToList();
        return context.Database.ExecuteSqlRawAsync(
            sql,
            [
                new NpgsqlParameter("now", NpgsqlDbType.Timestamp) { Value = now },
                new NpgsqlParameter("jobIds", NpgsqlDbType.Array | NpgsqlDbType.Bigint) { Value = jobs.Select(static job => job.Id).ToArray() },
                new NpgsqlParameter("messages", NpgsqlDbType.Array | NpgsqlDbType.Text)
                {
                    Value = jobs.Select(static job => CatalogAuditText.BoundErrorSummary(
                        job.Errors.Count == 0 ? null : job.Errors[^1].Error)).ToArray()
                }
            ],
            cancellationToken);
    }
}
