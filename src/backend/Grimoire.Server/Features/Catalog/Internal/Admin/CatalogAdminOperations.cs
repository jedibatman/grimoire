using System.Data;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using SummaryRecord = Grimoire.Server.Features.Catalog.Internal.Summaries.CatalogRefreshJobSummary;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

/// <summary>An import enqueue: the summary of the new or reused job, or the field errors.</summary>
internal sealed record CatalogImportOutcome(
    SummaryRecord? Job,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Errors);

/// <summary>A retry or cancel: the outcome, and the job's current summary unless it was not found.</summary>
internal sealed record CatalogJobActionOutcome(JobRecoveryOutcome Outcome, SummaryRecord? Job);

/// <summary>
/// The administrator operations every seam shares (design Decisions 11 and 12): the API, the
/// browser, and the <c>catalog-sync</c> and <c>jobs</c> commands. An import is validated by
/// <see cref="CatalogImportRequestNormalizer"/> and enqueued as one <c>catalog.refresh</c> job
/// in its own <c>READ COMMITTED</c> transaction; a partition conflict returns the existing job
/// unchanged with <c>conflict</c> set. A pricing enqueue requires a ready catalog. Job detail,
/// retry, and cancel describe only <c>catalog.refresh</c> and <c>catalog.pricing_refresh</c>
/// jobs; any other kind answers as missing.
/// </summary>
internal sealed class CatalogAdminOperations(
    IDbContextFactory<CatalogDbContext> contexts,
    IJobEnqueuer enqueuer,
    IJobRecovery recovery,
    CatalogRefreshJobSummaries summaries,
    CatalogConsoleReadModel console,
    ICatalogObservationProbe observations,
    IOptions<CatalogIngestionOptions> options,
    ILogger<CatalogAdminOperations> logger)
{
    private readonly ILogger _logger = logger;

    /// <summary>The stale scan, then the three console sections.</summary>
    public async Task<CatalogConsoleState> LoadConsoleAsync(CancellationToken cancellationToken)
    {
        var state = await console.LoadAsync(cancellationToken);
        TargetDiagnosticEvents.CatalogAdminConsoleLoaded(
            _logger,
            state.RefreshHealth.Degraded,
            state.CardData.Degraded,
            state.Pricing.Degraded);
        return state;
    }

    /// <summary>Validates <paramref name="input"/> and enqueues its refresh, or returns the field errors.</summary>
    public async Task<CatalogImportOutcome> EnqueueImportAsync(
        CatalogImportInput input,
        string transport,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var validation = CatalogImportRequestNormalizer.Validate(input, options.Value.ImportDirectory, _logger);
        if (validation.Args is not { } args)
        {
            TargetDiagnosticEvents.CatalogAdminImportRejected(_logger, transport, validation.Errors.Keys);
            return new CatalogImportOutcome(null, validation.Errors);
        }

        var summary = await EnqueueAsync(
            new JobRequest<CatalogRefreshJobArgs>(CatalogJobKinds.RefreshKind, args, CatalogJobKinds.RefreshUniqueKey(args)),
            cancellationToken);
        TargetDiagnosticEvents.CatalogAdminImportEnqueued(
            _logger,
            transport,
            summary.Id,
            args.SourceKind,
            args.Force,
            summary.Conflict,
            args.FromFile is not null,
            args.SetsFromFile is not null);
        return new CatalogImportOutcome(summary, validation.Errors);
    }

    /// <summary>
    /// Phoenix <c>enqueue_mtg_pricing_refresh/0</c>: an unforced remote pricing refresh, or
    /// <see langword="null"/>, with nothing written, while the catalog is not ready.
    /// </summary>
    public async Task<SummaryRecord?> EnqueuePricingAsync(string transport, CancellationToken cancellationToken)
    {
        var observation = await observations.ObserveAsync(cancellationToken);
        if (!observation.GeneralReady)
        {
            TargetDiagnosticEvents.CatalogAdminPricingRefused(_logger, transport);
            return null;
        }

        var args = new CatalogPricingRefreshJobArgs();
        var summary = await EnqueueAsync(
            new JobRequest<CatalogPricingRefreshJobArgs>(
                CatalogJobKinds.PricingRefreshKind,
                args,
                CatalogJobKinds.PricingRefreshUniqueKey(args)),
            cancellationToken);
        TargetDiagnosticEvents.CatalogAdminPricingEnqueued(_logger, transport, summary.Id, summary.Conflict);
        return summary;
    }

    /// <summary>A catalog or pricing refresh job with its audit outcome, or <see langword="null"/>.</summary>
    public Task<SummaryRecord?> GetJobAsync(long jobId, CancellationToken cancellationToken) =>
        summaries.GetAsync(jobId, cancellationToken);

    /// <summary>The Decision 6 retry as <paramref name="actor"/>, which <see cref="IJobRecovery"/> logs.</summary>
    public async Task<CatalogJobActionOutcome> RetryAsync(long jobId, string actor, CancellationToken cancellationToken) =>
        await SummarizeAsync(await recovery.RetryAsync(jobId, actor, cancellationToken), cancellationToken);

    /// <summary>The Decision 6 cancel as <paramref name="actor"/>, which <see cref="IJobRecovery"/> logs.</summary>
    public async Task<CatalogJobActionOutcome> CancelAsync(long jobId, string actor, CancellationToken cancellationToken) =>
        await SummarizeAsync(await recovery.CancelAsync(jobId, actor, cancellationToken), cancellationToken);

    private async Task<CatalogJobActionOutcome> SummarizeAsync(JobRecoveryResult result, CancellationToken cancellationToken)
    {
        // Recovery answers every kind that is not administrator-recoverable as not found; the
        // kind check here keeps the summary to the two kinds it describes.
        if (result.Outcome == JobRecoveryOutcome.NotFound ||
            result.Job is not { } job ||
            !CatalogRefreshJobSummaries.RefreshKinds.Contains(job.Kind, StringComparer.Ordinal))
        {
            return new CatalogJobActionOutcome(JobRecoveryOutcome.NotFound, null);
        }

        return new CatalogJobActionOutcome(result.Outcome, (await summaries.SummarizeAsync([job], cancellationToken))[0]);
    }

    /// <summary>
    /// One enqueue in its own <c>READ COMMITTED</c> transaction, the enqueue its last
    /// statement; the enlistment is released after the commit, then the job is summarized.
    /// </summary>
    private async Task<SummaryRecord> EnqueueAsync<TArgs>(JobRequest<TArgs> request, CancellationToken cancellationToken)
    {
        JobSummary job;
        bool conflict;
        await using (var context = await contexts.CreateDbContextAsync(cancellationToken))
        {
            context.Database.AutoSavepointsEnabled = false;
            await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            using var enqueued = await enqueuer.EnqueueAsync(transaction.GetDbTransaction(), request, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            job = enqueued.Job;
            conflict = enqueued.Conflict;
        }

        var summary = (await summaries.SummarizeAsync([job], cancellationToken))[0];
        return summary with { Conflict = conflict };
    }
}
