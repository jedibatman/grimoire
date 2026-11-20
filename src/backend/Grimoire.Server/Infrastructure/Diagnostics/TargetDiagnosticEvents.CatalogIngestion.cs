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
}
