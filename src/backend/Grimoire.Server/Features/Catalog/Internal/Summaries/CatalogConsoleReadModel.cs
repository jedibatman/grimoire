using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>One console section: its content, or an explicit degraded state with none.</summary>
internal sealed record CatalogConsoleSection<T>(T? Value, bool Degraded)
    where T : class
{
    public static CatalogConsoleSection<T> Loaded(T value) => new(value, false);

    public static CatalogConsoleSection<T> Failed() => new(null, true);
}

/// <summary>A refresh domain's queue counts (Phoenix <c>queue_state</c>).</summary>
internal sealed record CatalogRefreshQueueState(int QueuedCount, int ScheduledCount, int RunningCount, int ActiveCount);

/// <summary>One refresh-health row (Phoenix <c>list_refresh_domain_summaries/1</c>).</summary>
internal sealed record CatalogRefreshDomainSummary(
    string Domain,
    string DomainLabel,
    string RefreshLabel,
    string FreshnessStatus,
    DateTimeOffset? LatestSuccessAt,
    DateTimeOffset? LatestSuccessSourceUpdatedAt,
    string? LatestSuccessRecordStatus,
    int OpenFailureCount,
    IReadOnlyList<CatalogRefreshJobSummary> OpenFailures,
    CatalogRefreshQueueState QueueState);

/// <summary>The refresh-health section: one row per domain, card data then pricing.</summary>
internal sealed record CatalogRefreshHealth(IReadOnlyList<CatalogRefreshDomainSummary> Domains);

/// <summary>The smart-signal evidence of the card-data section, loaded within its own budget.</summary>
internal sealed record CatalogSignalEvidenceSection(IReadOnlyList<CatalogSignalEvidence> RecentEvaluations, bool Degraded);

/// <summary>The card-data section (Phoenix <c>load_card_data_state/0</c>).</summary>
internal sealed record CatalogCardDataSection(
    CatalogSnapshotFreshness SnapshotFreshness,
    CatalogRefreshJobSummary? LatestSnapshotAttempt,
    IReadOnlyList<CatalogRefreshJobSummary> RecentJobs,
    string SnapshotScheduleCron,
    string SignalScheduleCron,
    CatalogSignalEvidenceSection SignalEvidence);

/// <summary>A pricing audit row as the console shows the latest attempt.</summary>
internal sealed record CatalogPricingAttempt(
    Guid Id,
    string Status,
    string? DownloadUri,
    DateTimeOffset? SourceUpdatedAt,
    long? Size,
    int? MatchedPrintCount,
    int? UpdatedPrintCount,
    int? MissingPrintCount,
    string? ErrorSummary,
    long? JobId,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt)
{
    public static CatalogPricingAttempt From(CatalogPricingRefreshRow refresh)
    {
        ArgumentNullException.ThrowIfNull(refresh);

        return new CatalogPricingAttempt(
            refresh.Id,
            refresh.Status,
            refresh.DownloadUri,
            CatalogFreshness.Utc(refresh.SourceUpdatedAt),
            refresh.Size,
            refresh.MatchedPrintCount,
            refresh.UpdatedPrintCount,
            refresh.MissingPrintCount,
            refresh.ErrorSummary,
            refresh.TargetJobId,
            CatalogFreshness.Utc(refresh.StartedAt)!.Value,
            CatalogFreshness.Utc(refresh.FinishedAt));
    }
}

/// <summary>The pricing section (Phoenix <c>load_pricing_state/0</c>).</summary>
internal sealed record CatalogPricingSection(
    bool CatalogReady,
    CatalogPricingFreshness Freshness,
    string ScheduleCron,
    CatalogPricingAttempt? LatestAttempt,
    IReadOnlyList<CatalogRefreshJobSummary> RecentJobs);

/// <summary>The catalog sections of the operator console.</summary>
internal sealed record CatalogConsoleState(
    CatalogConsoleSection<CatalogRefreshHealth> RefreshHealth,
    CatalogConsoleSection<CatalogCardDataSection> CardData,
    CatalogConsoleSection<CatalogPricingSection> Pricing);

/// <summary>
/// The console read model (design Decisions 9 and 10), ported from Phoenix
/// <c>AdminLive.Index.assign_console_state/1</c>: the best-effort stale scan first, then
/// refresh health, card data, and pricing, each loaded independently so a failing source
/// renders only its own section degraded. The card data's smart-signal evidence has its own
/// budget of <see cref="SignalEvidenceBudget"/>; a slow or failing evidence source degrades
/// only that evidence. Product access and usage are absent until <c>migrate-analytics</c>
/// adds them.
/// </summary>
internal sealed class CatalogConsoleReadModel(
    CatalogStaleRefreshScan staleScan,
    CatalogRefreshJobSummaries summaries,
    CatalogFreshnessReader freshness,
    ICatalogSignalEvidenceReader signalEvidence,
    ICatalogObservationProbe observations,
    TimeProvider time,
    ILogger<CatalogConsoleReadModel> logger)
{
    /// <summary>Phoenix <c>@catalog_signal_load_timeout_ms</c>.</summary>
    public static readonly TimeSpan SignalEvidenceBudget = TimeSpan.FromMilliseconds(250);

    /// <summary>Phoenix <c>@recent_job_limit</c> and <c>@recent_signal_evaluation_limit</c>.</summary>
    public const int RecentLimit = 8;

    /// <summary>Phoenix <c>@refresh_health_failure_limit</c>.</summary>
    public const int OpenFailureLimit = 2;

    public const string RefreshHealthSection = "refresh_health";
    public const string CardDataSection = "card_data";
    public const string SignalEvidenceSection = "signal_evidence";
    public const string PricingSection = "pricing";

    private readonly ILogger _logger = logger;

    public async Task<CatalogConsoleState> LoadAsync(CancellationToken cancellationToken)
    {
        await ScanStaleAsync(cancellationToken);

        return new CatalogConsoleState(
            await LoadSectionAsync(RefreshHealthSection, LoadRefreshHealthAsync, cancellationToken),
            await LoadSectionAsync(CardDataSection, LoadCardDataAsync, cancellationToken),
            await LoadSectionAsync(PricingSection, LoadPricingAsync, cancellationToken));
    }

    private async Task ScanStaleAsync(CancellationToken cancellationToken)
    {
        try
        {
            await staleScan.RunAsync(cancellationToken);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            TargetDiagnosticEvents.CatalogStaleScanFailed(_logger, exception.GetType().Name);
        }
    }

    private async Task<CatalogConsoleSection<T>> LoadSectionAsync<T>(
        string section,
        Func<CancellationToken, Task<T>> load,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return CatalogConsoleSection<T>.Loaded(await load(cancellationToken));
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            TargetDiagnosticEvents.CatalogConsoleSectionDegraded(_logger, section, exception.GetType().Name);
            return CatalogConsoleSection<T>.Failed();
        }
    }

    private async Task<CatalogRefreshHealth> LoadRefreshHealthAsync(CancellationToken cancellationToken)
    {
        var snapshot = await freshness.SnapshotAsync(cancellationToken);
        var pricing = await freshness.PricingAsync(cancellationToken);
        return new CatalogRefreshHealth(
        [
            await DomainAsync(
                CatalogJobKinds.RefreshKind,
                "card_data",
                "Card Data",
                "Snapshot refresh",
                snapshot.Status,
                snapshot.LastRefreshedAt,
                snapshot.SourceUpdatedAt,
                snapshot.ImportStatus,
                cancellationToken),
            await DomainAsync(
                CatalogJobKinds.PricingRefreshKind,
                "pricing",
                "Pricing",
                "Pricing refresh",
                pricing.Status,
                pricing.LastRefreshedAt,
                pricing.SourceUpdatedAt,
                pricing.RefreshStatus,
                cancellationToken)
        ]);
    }

    private async Task<CatalogRefreshDomainSummary> DomainAsync(
        string kind,
        string domain,
        string domainLabel,
        string refreshLabel,
        string freshnessStatus,
        DateTimeOffset? latestSuccessAt,
        DateTimeOffset? latestSuccessSourceUpdatedAt,
        string? latestSuccessRecordStatus,
        CancellationToken cancellationToken)
    {
        var queued = await summaries.CountAsync(kind, JobStates.Available, cancellationToken);
        var scheduled = await summaries.CountAsync(kind, JobStates.Scheduled, cancellationToken);
        var running = await summaries.CountAsync(kind, JobStates.Executing, cancellationToken);
        var openFailureCount =
            await summaries.CountAsync(kind, JobStates.Retryable, cancellationToken) +
            await summaries.CountAsync(kind, JobStates.Discarded, cancellationToken);
        return new CatalogRefreshDomainSummary(
            domain,
            domainLabel,
            refreshLabel,
            freshnessStatus,
            latestSuccessAt,
            latestSuccessSourceUpdatedAt,
            latestSuccessRecordStatus,
            openFailureCount,
            await summaries.ListOpenFailuresAsync(kind, OpenFailureLimit, cancellationToken),
            new CatalogRefreshQueueState(queued, scheduled, running, queued + scheduled + running));
    }

    private async Task<CatalogCardDataSection> LoadCardDataAsync(CancellationToken cancellationToken)
    {
        var recentJobs = await summaries.ListRecentAsync(CatalogJobKinds.RefreshKind, RecentLimit, cancellationToken);
        return new CatalogCardDataSection(
            await freshness.SnapshotAsync(cancellationToken),
            recentJobs.FirstOrDefault(static job => job.SourceKind == CatalogAuditValues.SnapshotSourceKind),
            recentJobs,
            CatalogJobKinds.WeeklySnapshotCron,
            CatalogJobKinds.DailySignalCron,
            await LoadSignalEvidenceAsync(cancellationToken));
    }

    /// <summary>
    /// Phoenix <c>safe_list_catalog_signal_evaluation_summaries/0</c>: the evidence within
    /// <see cref="SignalEvidenceBudget"/>, or a degraded state when it fails or runs over (the
    /// slow load is then abandoned).
    /// </summary>
    private async Task<CatalogSignalEvidenceSection> LoadSignalEvidenceAsync(CancellationToken cancellationToken)
    {
        using var abandon = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            var rows = await signalEvidence
                .ListRecentAsync(RecentLimit, abandon.Token)
                .WaitAsync(SignalEvidenceBudget, time, cancellationToken);
            return new CatalogSignalEvidenceSection(rows, false);
        }
        catch (TimeoutException)
        {
            await abandon.CancelAsync();
            TargetDiagnosticEvents.CatalogConsoleSectionDegraded(_logger, SignalEvidenceSection, "timeout");
            return new CatalogSignalEvidenceSection([], true);
        }
        catch (Exception exception) when (!IsCancellation(exception, cancellationToken))
        {
            TargetDiagnosticEvents.CatalogConsoleSectionDegraded(_logger, SignalEvidenceSection, exception.GetType().Name);
            return new CatalogSignalEvidenceSection([], true);
        }
    }

    private async Task<CatalogPricingSection> LoadPricingAsync(CancellationToken cancellationToken)
    {
        var observation = await observations.ObserveAsync(cancellationToken);
        var latestAttempt = await freshness.LatestPricingAttemptAsync(cancellationToken);
        return new CatalogPricingSection(
            observation.GeneralReady,
            await freshness.PricingAsync(cancellationToken),
            CatalogJobKinds.DailyPricingCron,
            latestAttempt is null ? null : CatalogPricingAttempt.From(latestAttempt),
            await summaries.ListRecentAsync(CatalogJobKinds.PricingRefreshKind, RecentLimit, cancellationToken));
    }

    private static bool IsCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;
}
