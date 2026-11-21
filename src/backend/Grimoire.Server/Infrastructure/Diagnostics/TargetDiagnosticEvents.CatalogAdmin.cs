using System.Diagnostics;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog administrator-action events, in the <c>1520</c>–<c>1549</c> sub-block of the
/// catalog operations block (migrate-catalog-ingestion-operations design Decision 13): the
/// import and pricing enqueues of the API, browser, and <c>catalog-sync</c> seams, their
/// refusals, and console loads. Lane T owns this file. Job retry and cancel keep
/// <c>1610 JobAdministratorAction</c>. Events carry the transport, job id, source kind, fixed
/// outcome and field tokens, and whether a file was named: never a payload, a request body, a
/// server-local path, or connection details.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    private const string CatalogAdminCommandTraceId = "catalog";

    /// <summary>
    /// The request's trace id when an HTTP request is in flight (the one its Problem body and
    /// <c>X-Trace-Id</c> carry), otherwise the fixed command token.
    /// </summary>
    private static string CatalogAdminTraceId => Activity.Current?.Id ?? CatalogAdminCommandTraceId;

    /// <summary>The transport token of <c>POST /api/v1/admin/catalog/mtg/import</c>.</summary>
    public const string CatalogAdminPublicTransport = "api_v1";

    /// <summary>The transport token of the <c>/app-api/admin/**</c> routes.</summary>
    public const string CatalogAdminBrowserTransport = "app_api";

    /// <summary>The transport token of the <c>catalog-sync</c> and <c>jobs</c> commands.</summary>
    public const string CatalogAdminCommandTransport = "cli";

    public static void CatalogAdminImportEnqueued(
        ILogger logger,
        string transport,
        long jobId,
        string sourceKind,
        bool force,
        bool conflict,
        bool fromFile,
        bool setsFromFile)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var outcome = conflict ? "conflict" : "enqueued";
        var safeTransport = SafeTransport(transport);
        var safeSourceKind = SafeJobToken(sourceKind);
        LogCatalogAdminImportEnqueued(
            logger,
            CatalogAdminTraceId,
            "catalog_admin_import",
            outcome,
            safeTransport,
            jobId,
            safeSourceKind,
            force,
            fromFile,
            setsFromFile);
    }

    /// <summary>A refused import, by the refused field names only (for example <c>source_kind,from_file</c>).</summary>
    public static void CatalogAdminImportRejected(ILogger logger, string transport, IEnumerable<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeTransport = SafeTransport(transport);
        var safeFields = string.Join(',', fields.Select(SafeJobToken).Order(StringComparer.Ordinal));
        LogCatalogAdminImportRejected(logger, CatalogAdminTraceId, "catalog_admin_import", "rejected", safeTransport, safeFields);
    }

    /// <summary>
    /// An import body refused before validation: <c>malformed</c>, <c>unsupported_media_type</c>,
    /// or <c>too_large</c>. The body itself is never logged.
    /// </summary>
    public static void CatalogAdminImportBodyRefused(ILogger logger, string transport, string reason)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeTransport = SafeTransport(transport);
        var safeReason = SafeJobToken(reason);
        LogCatalogAdminImportBodyRefused(logger, CatalogAdminTraceId, "catalog_admin_import", "refused", safeTransport, safeReason);
    }

    public static void CatalogAdminPricingEnqueued(ILogger logger, string transport, long jobId, bool conflict)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var outcome = conflict ? "conflict" : "enqueued";
        var safeTransport = SafeTransport(transport);
        LogCatalogAdminPricingEnqueued(logger, CatalogAdminTraceId, "catalog_admin_pricing", outcome, safeTransport, jobId);
    }

    /// <summary>A pricing enqueue refused because the catalog is not ready; no job is written.</summary>
    public static void CatalogAdminPricingRefused(ILogger logger, string transport)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeTransport = SafeTransport(transport);
        LogCatalogAdminPricingRefused(logger, CatalogAdminTraceId, "catalog_admin_pricing", "not_ready", safeTransport);
    }

    /// <summary>A console load, with each section's degraded flag.</summary>
    public static void CatalogAdminConsoleLoaded(
        ILogger logger,
        bool refreshHealthDegraded,
        bool cardDataDegraded,
        bool pricingDegraded)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        LogCatalogAdminConsoleLoaded(
            logger,
            CatalogAdminTraceId,
            "catalog_admin_console",
            refreshHealthDegraded || cardDataDegraded || pricingDegraded ? "degraded" : "loaded",
            refreshHealthDegraded,
            cardDataDegraded,
            pricingDegraded);
    }

    private static string SafeTransport(string transport)
    {
        return transport is CatalogAdminPublicTransport or CatalogAdminBrowserTransport or CatalogAdminCommandTransport
            ? transport
            : "unknown";
    }

    [LoggerMessage(EventId = 1520, EventName = "CatalogAdminImportEnqueued", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} transport={transport} jobId={jobId} sourceKind={sourceKind} force={force} fromFile={fromFile} setsFromFile={setsFromFile}")]
    private static partial void LogCatalogAdminImportEnqueued(ILogger logger, string traceId, string route, string outcome, string transport, long jobId, string sourceKind, bool force, bool fromFile, bool setsFromFile);

    [LoggerMessage(EventId = 1521, EventName = "CatalogAdminImportRejected", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} transport={transport} fields={fields}")]
    private static partial void LogCatalogAdminImportRejected(ILogger logger, string traceId, string route, string outcome, string transport, string fields);

    [LoggerMessage(EventId = 1522, EventName = "CatalogAdminImportBodyRefused", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} transport={transport} reason={reason}")]
    private static partial void LogCatalogAdminImportBodyRefused(ILogger logger, string traceId, string route, string outcome, string transport, string reason);

    [LoggerMessage(EventId = 1523, EventName = "CatalogAdminPricingEnqueued", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} transport={transport} jobId={jobId}")]
    private static partial void LogCatalogAdminPricingEnqueued(ILogger logger, string traceId, string route, string outcome, string transport, long jobId);

    [LoggerMessage(EventId = 1524, EventName = "CatalogAdminPricingRefused", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} transport={transport}")]
    private static partial void LogCatalogAdminPricingRefused(ILogger logger, string traceId, string route, string outcome, string transport);

    [LoggerMessage(EventId = 1525, EventName = "CatalogAdminConsoleLoaded", Level = LogLevel.Information,
        Message = "Catalog traceId={traceId} route={route} outcome={outcome} refreshHealthDegraded={refreshHealthDegraded} cardDataDegraded={cardDataDegraded} pricingDegraded={pricingDegraded}")]
    private static partial void LogCatalogAdminConsoleLoaded(ILogger logger, string traceId, string route, string outcome, bool refreshHealthDegraded, bool cardDataDegraded, bool pricingDegraded);
}
