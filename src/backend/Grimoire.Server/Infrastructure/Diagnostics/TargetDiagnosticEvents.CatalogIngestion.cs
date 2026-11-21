namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog ingestion events, in the <c>1550</c>–<c>1579</c> sub-block of the catalog
/// operations block (migrate-catalog-ingestion-operations design Decision 13): the Scryfall
/// source, source preparation, streaming, the import lifecycle, bootstrap, and the seed
/// refresh. Lane I owns this file. Events carry counts, elapsed time, fixed outcome tokens,
/// and base file names only: never payloads, file contents, full server-local paths, or set
/// codes.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    private const string CatalogTraceId = "catalog";

    public static void CatalogBulkFileDownloaded(ILogger logger, string fileName, long bytes, double elapsedMs)
    {
        LogCatalogBulkFileDownloaded(logger, CatalogTraceId, "catalog_source", "downloaded", fileName, bytes, elapsedMs);
    }

    /// <summary>An existing cache file reused without validation, as the baseline specifies.</summary>
    public static void CatalogBulkFileReused(ILogger logger, string fileName)
    {
        LogCatalogBulkFileReused(logger, CatalogTraceId, "catalog_source", "reused", fileName);
    }

    /// <summary>A server-local path refused by confinement; <paramref name="fileName"/> is its base name only.</summary>
    public static void CatalogImportPathRefused(ILogger logger, string field, string reason, string fileName)
    {
        LogCatalogImportPathRefused(logger, CatalogTraceId, "catalog_source", "refused", field, reason, fileName);
    }

    public static void CatalogCardSourceStreamed(
        ILogger logger,
        int elements,
        int prints,
        int duplicates,
        int skipped,
        double elapsedMs)
    {
        LogCatalogCardSourceStreamed(logger, CatalogTraceId, "catalog_import", "streamed", elements, prints, duplicates, skipped, elapsedMs);
    }

    public static void CatalogSeedRefreshCompleted(
        ILogger logger,
        int prints,
        int oracles,
        int sets,
        int symbols,
        double elapsedMs)
    {
        LogCatalogSeedRefreshCompleted(logger, CatalogTraceId, "catalog_seed_refresh", "completed", prints, oracles, sets, symbols, elapsedMs);
    }

    /// <summary>A failed seed refresh, named by the exception type only.</summary>
    public static void CatalogSeedRefreshFailed(ILogger logger, string errorType, double elapsedMs)
    {
        LogCatalogSeedRefreshFailed(logger, CatalogTraceId, "catalog_seed_refresh", "failed", errorType, elapsedMs);
    }

    public static void CatalogSymbologyCopyUpdated(ILogger logger, int bytes)
    {
        LogCatalogSymbologyCopyUpdated(logger, CatalogTraceId, "catalog_seed_refresh", "symbology_copy_updated", bytes);
    }

    public static void CatalogImportStarted(ILogger logger, string route, string sourceKind, Guid importId, long? jobId)
    {
        LogCatalogImportStarted(logger, CatalogTraceId, route, "started", sourceKind, importId, jobId);
    }

    /// <summary>An unchanged source skipped; <paramref name="stage"/> is <c>pre_lock</c> or <c>under_lock</c>.</summary>
    public static void CatalogImportSkipped(ILogger logger, string route, string stage, Guid importId, long? jobId)
    {
        LogCatalogImportSkipped(logger, CatalogTraceId, route, "skipped", stage, importId, jobId);
    }

    /// <summary>A current seed left as it is; <paramref name="stage"/> is <c>pre_lock</c> or <c>under_lock</c>.</summary>
    public static void CatalogImportNoOp(ILogger logger, string route, string stage, long? jobId)
    {
        LogCatalogImportNoOp(logger, CatalogTraceId, route, "noop", stage, jobId);
    }

    public static void CatalogImportCompleted(
        ILogger logger,
        string route,
        Guid importId,
        long? jobId,
        int prints,
        int oracles,
        int sets,
        int skipped,
        string fileName,
        double elapsedMs)
    {
        LogCatalogImportCompleted(logger, CatalogTraceId, route, "completed", importId, jobId, prints, oracles, sets, skipped, fileName, elapsedMs);
    }

    /// <summary>A failed import, named by its phase and exception type only.</summary>
    public static void CatalogImportFailed(ILogger logger, string route, string phase, string errorType, Guid? importId, long? jobId)
    {
        LogCatalogImportFailed(logger, CatalogTraceId, route, "failed", phase, errorType, importId, jobId);
    }

    public static void CatalogWriteLockWaitExpired(ILogger logger, string route, double maxWaitSeconds)
    {
        LogCatalogWriteLockWaitExpired(logger, CatalogTraceId, route, "lock_wait_expired", maxWaitSeconds);
    }

    /// <summary>An import refused before any audit because the catalog cannot take writes; <paramref name="reason"/> is the state reason token.</summary>
    public static void CatalogImportRefused(ILogger logger, string route, string state, string reason)
    {
        LogCatalogImportRefused(logger, CatalogTraceId, route, "refused", state, reason);
    }

    public static void CatalogWriteLockAcquired(ILogger logger, string route, double waitMs)
    {
        LogCatalogWriteLockAcquired(logger, CatalogTraceId, route, "lock_acquired", waitMs);
    }

    /// <summary>A <c>catalog-bootstrap</c> run that exits <c>1</c>, named by the exception type only.</summary>
    public static void CatalogBootstrapFailed(ILogger logger, string errorType)
    {
        LogCatalogBootstrapFailed(logger, CatalogTraceId, "catalog_bootstrap", "failed", errorType);
    }

    [LoggerMessage(EventId = 1550, EventName = "CatalogBulkFileDownloaded", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} file={fileName} bytes={bytes} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogBulkFileDownloaded(ILogger logger, string traceId, string route, string outcome, string fileName, long bytes, double elapsedMs);

    [LoggerMessage(EventId = 1551, EventName = "CatalogBulkFileReused", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} file={fileName}")]
    private static partial void LogCatalogBulkFileReused(ILogger logger, string traceId, string route, string outcome, string fileName);

    [LoggerMessage(EventId = 1552, EventName = "CatalogImportPathRefused", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} field={field} reason={reason} file={fileName}")]
    private static partial void LogCatalogImportPathRefused(ILogger logger, string traceId, string route, string outcome, string field, string reason, string fileName);

    [LoggerMessage(EventId = 1553, EventName = "CatalogCardSourceStreamed", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} elements={elements} prints={prints} duplicates={duplicates} skipped={skipped} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogCardSourceStreamed(ILogger logger, string traceId, string route, string outcome, int elements, int prints, int duplicates, int skipped, double elapsedMs);

    [LoggerMessage(EventId = 1554, EventName = "CatalogSeedRefreshCompleted", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} prints={prints} oracles={oracles} sets={sets} symbols={symbols} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogSeedRefreshCompleted(ILogger logger, string traceId, string route, string outcome, int prints, int oracles, int sets, int symbols, double elapsedMs);

    [LoggerMessage(EventId = 1555, EventName = "CatalogSeedRefreshFailed", Level = LogLevel.Error,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} error={errorType} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogSeedRefreshFailed(ILogger logger, string traceId, string route, string outcome, string errorType, double elapsedMs);

    [LoggerMessage(EventId = 1556, EventName = "CatalogSymbologyCopyUpdated", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} bytes={bytes}")]
    private static partial void LogCatalogSymbologyCopyUpdated(ILogger logger, string traceId, string route, string outcome, int bytes);

    [LoggerMessage(EventId = 1557, EventName = "CatalogImportStarted", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} sourceKind={sourceKind} importId={importId} jobId={jobId}")]
    private static partial void LogCatalogImportStarted(ILogger logger, string traceId, string route, string outcome, string sourceKind, Guid importId, long? jobId);

    [LoggerMessage(EventId = 1558, EventName = "CatalogImportSkipped", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} stage={stage} importId={importId} jobId={jobId}")]
    private static partial void LogCatalogImportSkipped(ILogger logger, string traceId, string route, string outcome, string stage, Guid importId, long? jobId);

    [LoggerMessage(EventId = 1559, EventName = "CatalogImportNoOp", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} stage={stage} jobId={jobId}")]
    private static partial void LogCatalogImportNoOp(ILogger logger, string traceId, string route, string outcome, string stage, long? jobId);

    [LoggerMessage(EventId = 1560, EventName = "CatalogImportCompleted", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} importId={importId} jobId={jobId} prints={prints} oracles={oracles} sets={sets} skipped={skipped} file={fileName} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogImportCompleted(ILogger logger, string traceId, string route, string outcome, Guid importId, long? jobId, int prints, int oracles, int sets, int skipped, string fileName, double elapsedMs);

    [LoggerMessage(EventId = 1561, EventName = "CatalogImportFailed", Level = LogLevel.Error,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} phase={phase} error={errorType} importId={importId} jobId={jobId}")]
    private static partial void LogCatalogImportFailed(ILogger logger, string traceId, string route, string outcome, string phase, string errorType, Guid? importId, long? jobId);

    [LoggerMessage(EventId = 1562, EventName = "CatalogWriteLockWaitExpired", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} maxWaitSeconds={maxWaitSeconds}")]
    private static partial void LogCatalogWriteLockWaitExpired(ILogger logger, string traceId, string route, string outcome, double maxWaitSeconds);

    [LoggerMessage(EventId = 1563, EventName = "CatalogImportRefused", Level = LogLevel.Warning,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} state={state} reason={reason}")]
    private static partial void LogCatalogImportRefused(ILogger logger, string traceId, string route, string outcome, string state, string reason);

    [LoggerMessage(EventId = 1564, EventName = "CatalogWriteLockAcquired", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} waitMs={waitMs}")]
    private static partial void LogCatalogWriteLockAcquired(ILogger logger, string traceId, string route, string outcome, double waitMs);

    [LoggerMessage(EventId = 1565, EventName = "CatalogBootstrapFailed", Level = LogLevel.Error,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} error={errorType}")]
    private static partial void LogCatalogBootstrapFailed(ILogger logger, string traceId, string route, string outcome, string errorType);
}
