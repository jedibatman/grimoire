namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog recurring-work events, in the <c>1580</c>–<c>1599</c> sub-block of the catalog
/// operations block (migrate-catalog-ingestion-operations design Decision 13): pricing
/// refresh, refresh signal decisions, and the console read model's degraded sections. Lane R
/// owns this file. Events carry the job id, audit id, counts, elapsed time, and fixed outcome
/// tokens only: never payloads, file contents, full server-local paths, or set codes beyond
/// the bounded signal summary.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    private const string CatalogRecurringTraceId = "catalog";

    public static void CatalogPricingRefreshCompleted(
        ILogger logger,
        long? jobId,
        Guid auditId,
        int matched,
        int updated,
        int missing,
        double elapsedMs)
    {
        LogCatalogPricingRefreshCompleted(logger, CatalogRecurringTraceId, "catalog_pricing", "completed", jobId, auditId, matched, updated, missing, elapsedMs);
    }

    public static void CatalogPricingRefreshSkipped(ILogger logger, long? jobId, Guid auditId)
    {
        LogCatalogPricingRefreshSkipped(logger, CatalogRecurringTraceId, "catalog_pricing", "skipped", jobId, auditId);
    }

    /// <summary>
    /// A failed pricing refresh, by stage (<c>not_ready</c>, <c>fetch</c>, or <c>run</c>) and
    /// exception type only.
    /// </summary>
    public static void CatalogPricingRefreshFailed(
        ILogger logger,
        long? jobId,
        Guid auditId,
        string stage,
        string errorType,
        double elapsedMs)
    {
        LogCatalogPricingRefreshFailed(logger, CatalogRecurringTraceId, "catalog_pricing", "failed", jobId, auditId, stage, errorType, elapsedMs);
    }

    /// <summary>A persisted refresh signal evaluation; set codes appear only as their count.</summary>
    public static void CatalogSignalEvaluated(
        ILogger logger,
        long? jobId,
        Guid evaluationId,
        string decision,
        int signalKeys,
        int setCodes,
        long? snapshotJobId,
        double elapsedMs)
    {
        LogCatalogSignalEvaluated(logger, CatalogRecurringTraceId, "catalog_signal", decision, jobId, evaluationId, signalKeys, setCodes, snapshotJobId, elapsedMs);
    }

    /// <summary>A console section rendered degraded, by section token and a fixed reason (an exception type or <c>timeout</c>).</summary>
    public static void CatalogConsoleSectionDegraded(ILogger logger, string section, string reason)
    {
        LogCatalogConsoleSectionDegraded(logger, CatalogRecurringTraceId, "catalog_console", "degraded", section, reason);
    }

    /// <summary>The stale scan discarded jobs and failed their linked <c>started</c> audits.</summary>
    public static void CatalogStaleAuditsFailed(ILogger logger, int jobs, int imports, int pricingRefreshes)
    {
        LogCatalogStaleAuditsFailed(logger, CatalogRecurringTraceId, "catalog_console", "stale_audits_failed", jobs, imports, pricingRefreshes);
    }

    /// <summary>The best-effort stale scan failed; the console still loads.</summary>
    public static void CatalogStaleScanFailed(ILogger logger, string errorType)
    {
        LogCatalogStaleScanFailed(logger, CatalogRecurringTraceId, "catalog_console", "stale_scan_failed", errorType);
    }

    [LoggerMessage(EventId = 1580, EventName = "CatalogPricingRefreshCompleted", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} jobId={jobId} auditId={auditId} matched={matched} updated={updated} missing={missing} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogPricingRefreshCompleted(ILogger logger, string traceId, string route, string outcome, long? jobId, Guid auditId, int matched, int updated, int missing, double elapsedMs);

    [LoggerMessage(EventId = 1581, EventName = "CatalogPricingRefreshSkipped", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} jobId={jobId} auditId={auditId}")]
    private static partial void LogCatalogPricingRefreshSkipped(ILogger logger, string traceId, string route, string outcome, long? jobId, Guid auditId);

    [LoggerMessage(EventId = 1582, EventName = "CatalogPricingRefreshFailed", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} jobId={jobId} auditId={auditId} stage={stage} error={errorType} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogPricingRefreshFailed(ILogger logger, string traceId, string route, string outcome, long? jobId, Guid auditId, string stage, string errorType, double elapsedMs);

    [LoggerMessage(EventId = 1583, EventName = "CatalogSignalEvaluated", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} jobId={jobId} evaluationId={evaluationId} signalKeys={signalKeys} setCodes={setCodes} snapshotJobId={snapshotJobId} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogSignalEvaluated(ILogger logger, string traceId, string route, string outcome, long? jobId, Guid evaluationId, int signalKeys, int setCodes, long? snapshotJobId, double elapsedMs);

    [LoggerMessage(EventId = 1584, EventName = "CatalogConsoleSectionDegraded", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} section={section} reason={reason}")]
    private static partial void LogCatalogConsoleSectionDegraded(ILogger logger, string traceId, string route, string outcome, string section, string reason);

    [LoggerMessage(EventId = 1585, EventName = "CatalogStaleAuditsFailed", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} jobs={jobs} imports={imports} pricingRefreshes={pricingRefreshes}")]
    private static partial void LogCatalogStaleAuditsFailed(ILogger logger, string traceId, string route, string outcome, int jobs, int imports, int pricingRefreshes);

    [LoggerMessage(EventId = 1586, EventName = "CatalogStaleScanFailed", Level = LogLevel.Error,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} error={errorType}")]
    private static partial void LogCatalogStaleScanFailed(ILogger logger, string traceId, string route, string outcome, string errorType);
}
