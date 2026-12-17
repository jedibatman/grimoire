using System.Diagnostics;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The collection event block, <c>1700</c>–<c>1799</c>:
/// <list type="bullet">
/// <item><c>1700</c>–<c>1709</c>, the shape step: created, verified, refused by object
/// class, and ownership refused.</item>
/// <item><c>1710</c>–<c>1719</c>, mutations: committed, validation refused (field keys
/// only), not found, observer failure <c>1712</c>, retry <c>1713</c>, retry exhausted
/// <c>1714</c>, and the print-lock backstop.</item>
/// <item><c>1720</c>–<c>1729</c>, unavailable outcomes by state.</item>
/// <item><c>1730</c>–<c>1739</c>, imports: previewed, applied, and refused as stale or
/// incomplete, by row counts and issue-code counts only.</item>
/// <item><c>1740</c>–<c>1749</c>, lookups: an exact add undo <c>1740</c>, by its four counts,
/// and a lookup route's refused parameters <c>1741</c>, by route token and field keys
/// only.</item>
/// <item><c>1750</c>–<c>1759</c>, portability: an export written <c>1750</c> and an export
/// aborted after its headers <c>1751</c>, each by format, transport, copy counts, and (for
/// <c>1751</c>) reason; a backup import previewed <c>1752</c>, applied <c>1753</c>, and refused
/// as stale or incomplete <c>1754</c>, by mode, the account match token (never the marker),
/// whose ids are written, counts, issue-code counts, and outcome and reason tokens; <c>1755</c>–<c>1759</c> are
/// reserved.</item>
/// </list>
/// Events carry the transport, mutation kind, counts, elapsed time, and fixed outcome,
/// reason, and field tokens: never a name, set code, collector number, note, card, print,
/// or owner identifier, a validation value, or a request body.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The first event id of the collection block.</summary>
    internal const int CollectionFirstEventId = 1700;

    /// <summary>The last event id of the collection block.</summary>
    internal const int CollectionLastEventId = 1799;

    internal const int CollectionShapeFirstEventId = 1700;
    internal const int CollectionShapeLastEventId = 1709;
    internal const int CollectionMutationFirstEventId = 1710;
    internal const int CollectionMutationLastEventId = 1719;
    internal const int CollectionUnavailableFirstEventId = 1720;
    internal const int CollectionUnavailableLastEventId = 1729;
    internal const int CollectionImportFirstEventId = 1730;
    internal const int CollectionImportLastEventId = 1739;
    internal const int CollectionLookupFirstEventId = 1740;
    internal const int CollectionLookupLastEventId = 1749;
    internal const int CollectionPortabilityFirstEventId = 1750;
    internal const int CollectionPortabilityLastEventId = 1759;

    /// <summary>The transport token of <c>/api/v1/cards/**</c>.</summary>
    public const string CollectionPublicTransport = "api_v1";

    /// <summary>The transport token of <c>/app-api/collection/cards/**</c>.</summary>
    public const string CollectionBrowserTransport = "app_api";

    private const string CollectionTraceIdFallback = "collection";

    private static string CollectionTraceId => Activity.Current?.Id ?? CollectionTraceIdFallback;

    public static void CollectionShapeCreated(ILogger logger, string manifestVersion)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogCollectionShapeCreated(logger, LifecycleTraceId, "migrate", "created", safeVersion);
    }

    public static void CollectionShapeVerified(ILogger logger, string manifestVersion)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogCollectionShapeVerified(logger, LifecycleTraceId, "migrate", "verified", safeVersion);
    }

    public static void CollectionShapeRefused(ILogger logger, string reason, string objectClass, string manifestVersion)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeObjectClass = SafeToken(objectClass, "unknown");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogCollectionShapeRefused(logger, LifecycleTraceId, "migrate", "refused", safeReason, safeObjectClass, safeVersion);
    }

    public static void CollectionShapeOwnershipRefused(ILogger logger, string reason, string manifestVersion)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogCollectionShapeOwnershipRefused(logger, LifecycleTraceId, "migrate", "refused", safeReason, safeVersion);
    }

    /// <summary>A committed create, update, or delete, by counts only.</summary>
    public static void CollectionMutationCommitted(
        ILogger logger,
        string transport,
        string kind,
        int copiesAdded,
        int copiesRemoved,
        int groupSize,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        LogCollectionMutationCommitted(
            logger,
            traceId,
            "collection_mutation",
            "committed",
            safeTransport,
            safeKind,
            copiesAdded,
            copiesRemoved,
            groupSize,
            elapsedMs);
    }

    /// <summary>A mutation refused by validation, by its refused field keys only.</summary>
    public static void CollectionMutationRejected(ILogger logger, string transport, string kind, IEnumerable<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        var safeFields = string.Join(
            ',',
            fields.Select(static field => SafeToken(field, "unknown")).Distinct().Order(StringComparer.Ordinal));
        LogCollectionMutationRejected(logger, traceId, "collection_mutation", "rejected", safeTransport, safeKind, safeFields);
    }

    /// <summary>An observer threw after commit; the mutation stands. Only the exception type is kept.</summary>
    public static void CollectionMutationObserverFailed(ILogger logger, string kind, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var traceId = CollectionTraceId;
        var safeKind = SafeToken(kind, "unknown");
        var errorType = exception.GetType().Name;
        LogCollectionMutationObserverFailed(logger, traceId, "collection_mutation", "observer_failed", safeKind, errorType);
    }

    /// <summary>A deadlock or re-verification failure that the mutation retries.</summary>
    public static void CollectionMutationRetried(ILogger logger, string transport, string kind, int attempt, string reason)
    {
        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        var safeReason = SafeToken(reason, "unknown");
        LogCollectionMutationRetried(logger, traceId, "collection_mutation", "retried", safeTransport, safeKind, attempt, safeReason);
    }

    /// <summary>The retries ran out; the transport answers the collection conflict.</summary>
    public static void CollectionMutationRetryExhausted(ILogger logger, string transport, string kind, int attempts)
    {
        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        LogCollectionMutationRetryExhausted(logger, traceId, "collection_mutation", "conflict", safeTransport, safeKind, attempts);
    }

    /// <summary>The addressed copy is absent or another owner's.</summary>
    public static void CollectionCardNotFound(ILogger logger, string transport, string kind)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        LogCollectionCardNotFound(logger, traceId, "collection_mutation", "not_found", safeTransport, safeKind);
    }

    /// <summary>A referenced print vanished between resolution and commit, caught by the print lock.</summary>
    public static void CollectionPrintLockBackstopHit(ILogger logger, string transport, string kind)
    {
        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeKind = SafeToken(kind, "unknown");
        LogCollectionPrintLockBackstopHit(logger, traceId, "collection_mutation", "print_lock_backstop", safeTransport, safeKind);
    }

    /// <summary>A collection request refused because the collection is unavailable, by state.</summary>
    public static void CollectionUnavailable(ILogger logger, string transport, string state, string reason)
    {
        var traceId = CollectionTraceId;
        var safeTransport = SafeCollectionTransport(transport);
        var safeReason = SafeToken(reason, "unknown");
        if (state == "absent")
        {
            LogCollectionUnavailableAbsent(logger, traceId, "collection", "unavailable", safeTransport, safeReason);
        }
        else
        {
            LogCollectionUnavailableIncompatible(logger, traceId, "collection", "unavailable", safeTransport, safeReason);
        }
    }

    /// <summary>
    /// An import preview: whether it is complete, its row counts, the skipped rows' issue codes
    /// with counts, and its file-level issue codes.
    /// </summary>
    public static void CollectionImportPreviewed(
        ILogger logger,
        bool complete,
        int rowsRead,
        int importableRows,
        int skippedRows,
        IEnumerable<string> skippedCodes,
        IEnumerable<string> fileCodes,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeSkippedCodes = CodeCounts(skippedCodes);
        var safeFileCodes = CodeCounts(fileCodes);
        LogCollectionImportPreviewed(
            logger,
            traceId,
            "collection_import",
            complete ? "complete" : "incomplete",
            rowsRead,
            importableRows,
            skippedRows,
            safeSkippedCodes,
            safeFileCodes,
            elapsedMs);
    }

    /// <summary>A committed import: its row counts, the skipped rows' issue codes with counts, and the copies added.</summary>
    public static void CollectionImportApplied(
        ILogger logger,
        int rowsRead,
        int importableRows,
        int skippedRows,
        IEnumerable<string> skippedCodes,
        int copiesAdded,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeSkippedCodes = CodeCounts(skippedCodes);
        LogCollectionImportApplied(
            logger,
            traceId,
            "collection_import",
            "committed",
            rowsRead,
            importableRows,
            skippedRows,
            safeSkippedCodes,
            copiesAdded,
            elapsedMs);
    }

    /// <summary>
    /// An import apply refused as <c>stale</c> or <c>incomplete</c>, with its reason token, the
    /// rebuilt preview's row counts, its skipped rows' issue codes with counts, and its
    /// file-level issue codes.
    /// </summary>
    public static void CollectionImportRefused(
        ILogger logger,
        string outcome,
        string reason,
        int rowsRead,
        int importableRows,
        int skippedRows,
        IEnumerable<string> skippedCodes,
        IEnumerable<string> fileCodes,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeSkippedCodes = CodeCounts(skippedCodes);
        var safeOutcome = outcome is "stale" or "incomplete" ? outcome : "unknown";
        var safeReason = SafeToken(reason, "unknown");
        var safeFileCodes = CodeCounts(fileCodes);
        LogCollectionImportRefused(
            logger,
            traceId,
            "collection_import",
            safeOutcome,
            safeReason,
            rowsRead,
            importableRows,
            skippedRows,
            safeSkippedCodes,
            safeFileCodes,
            elapsedMs);
    }

    /// <summary>
    /// A lookup route refused its parameters: the route token (<c>list</c>,
    /// <c>owned_counts</c>, or <c>undo_add</c>) and the refused field keys only.
    /// </summary>
    public static void CollectionLookupRefused(ILogger logger, string route, IEnumerable<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeRoute = route is "list" or "owned_counts" or "undo_add" ? route : "unknown";
        var safeFields = string.Join(
            ',',
            fields.Select(static field => SafeToken(field, "unknown")).Distinct().Order(StringComparer.Ordinal));
        LogCollectionLookupRefused(logger, traceId, safeRoute, "refused", safeFields);
    }

    /// <summary>
    /// An exact add undo ended, with or without removing a copy: the distinct identifiers it
    /// was asked for, and how many it removed, kept as changed, and found missing.
    /// </summary>
    public static void CollectionAddUndone(
        ILogger logger,
        int requestedCopies,
        int removedCopies,
        int changedCopies,
        int missingCopies,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        LogCollectionAddUndone(
            logger,
            CollectionTraceId,
            "undo_add",
            "undone",
            requestedCopies,
            removedCopies,
            changedCopies,
            missingCopies,
            elapsedMs);
    }

    /// <summary>
    /// An export that wrote its whole file: the format, the transport, the copies written, the
    /// copies the format leaves out, and the elapsed time.
    /// </summary>
    public static void CollectionExported(
        ILogger logger,
        string format,
        string transport,
        int copiesWritten,
        int copiesLeftOut,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeFormat = SafeExportFormat(format);
        var safeTransport = SafeCollectionTransport(transport);
        LogCollectionExported(
            logger,
            traceId,
            "collection_export",
            "exported",
            safeFormat,
            safeTransport,
            copiesWritten,
            copiesLeftOut,
            elapsedMs);
    }

    /// <summary>
    /// An export aborted after its headers were sent: the format, the transport, the reason
    /// (<c>database</c>, <c>write_timeout</c>, or <c>client_disconnected</c>), the copies
    /// flushed before the abort, and the elapsed time.
    /// </summary>
    public static void CollectionExportAborted(
        ILogger logger,
        string format,
        string transport,
        string reason,
        int copiesWritten,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeFormat = SafeExportFormat(format);
        var safeTransport = SafeCollectionTransport(transport);
        var safeReason = reason is "database" or "write_timeout" or "client_disconnected" ? reason : "unknown";
        LogCollectionExportAborted(
            logger,
            traceId,
            "collection_export",
            "aborted",
            safeFormat,
            safeTransport,
            safeReason,
            copiesWritten,
            elapsedMs);
    }

    /// <summary>
    /// A backup preview: the mode, the account match (<c>same</c>, <c>none</c>, <c>other</c>,
    /// or <c>unknown</c>), whose ids it would write (<c>file</c>, <c>new</c>, or <c>unknown</c>),
    /// completeness, the seven totals, the row issue codes with their counts
    /// (warnings included), the file-level issue code if any, and the elapsed time.
    /// </summary>
    public static void CollectionBackupPreviewed(
        ILogger logger,
        string mode,
        string account,
        string ids,
        bool complete,
        int copiesRead,
        int copiesToCreate,
        int copiesToUpdate,
        int copiesUnchanged,
        int copiesKeptNewer,
        int copiesSkipped,
        int copiesToDelete,
        IEnumerable<string> issueCodes,
        IEnumerable<string> fileCodes,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeMode = SafeBackupMode(mode);
        var safeAccount = SafeBackupAccount(account);
        var safeIds = SafeBackupIds(ids);
        var safeIssueCodes = CodeCounts(issueCodes);
        var safeFileCodes = CodeCounts(fileCodes);
        LogCollectionBackupPreviewed(
            logger,
            traceId,
            "collection_import",
            complete ? "complete" : "incomplete",
            safeMode,
            safeAccount,
            safeIds,
            copiesRead,
            copiesToCreate,
            copiesToUpdate,
            copiesUnchanged,
            copiesKeptNewer,
            copiesSkipped,
            copiesToDelete,
            safeIssueCodes,
            safeFileCodes,
            elapsedMs);
    }

    /// <summary>
    /// A backup apply that ended, with or without writing: the mode, the account match
    /// (<c>same</c>, <c>none</c>, or <c>other</c>), whose ids it wrote (<c>file</c> or
    /// <c>new</c>), the six applied counts, and the elapsed time.
    /// </summary>
    public static void CollectionBackupApplied(
        ILogger logger,
        string mode,
        string account,
        string ids,
        int copiesCreated,
        int copiesUpdated,
        int copiesDeleted,
        int copiesUnchanged,
        int copiesKeptNewer,
        int copiesSkipped,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = CollectionTraceId;
        var safeMode = SafeBackupMode(mode);
        var safeAccount = SafeBackupAccount(account);
        var safeIds = SafeBackupIds(ids);
        LogCollectionBackupApplied(
            logger,
            traceId,
            "collection_import",
            "applied",
            safeMode,
            safeAccount,
            safeIds,
            copiesCreated,
            copiesUpdated,
            copiesDeleted,
            copiesUnchanged,
            copiesKeptNewer,
            copiesSkipped,
            elapsedMs);
    }

    /// <summary>
    /// A backup apply refused as <c>stale</c> (reason <c>preview_fingerprint</c> or
    /// <c>catalog_reference</c>) or <c>incomplete</c>, with its mode.
    /// </summary>
    public static void CollectionBackupRefused(ILogger logger, string mode, string outcome, string reason)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = outcome is "stale" or "incomplete" ? outcome : "unknown";
        var safeReason = reason is "preview_fingerprint" or "catalog_reference" or "incomplete" ? reason : "unknown";
        var traceId = CollectionTraceId;
        var safeMode = SafeBackupMode(mode);
        LogCollectionBackupRefused(logger, traceId, "collection_import", safeOutcome, safeMode, safeReason);
    }

    private static string SafeBackupMode(string mode) =>
        mode is "merge" or "replace" ? mode : "unknown";

    private static string SafeBackupAccount(string account) =>
        account is "same" or "none" or "other" ? account : "unknown";

    private static string SafeBackupIds(string ids) =>
        ids is "file" or "new" ? ids : "unknown";

    // The format ids hold a hyphen, which SafeToken refuses, so the known ids are a closed set.
    private static string SafeExportFormat(string format) =>
        format is "grimoire-backup" or "manabox-csv" ? format : "unknown";

    /// <summary>Each distinct code as <c>code:count</c>, in ordinal order, comma-separated.</summary>
    private static string CodeCounts(IEnumerable<string> codes)
    {
        ArgumentNullException.ThrowIfNull(codes);
        return string.Join(
            ',',
            codes
                .Select(static code => SafeToken(code, "unknown"))
                .GroupBy(static code => code, StringComparer.Ordinal)
                .OrderBy(static group => group.Key, StringComparer.Ordinal)
                .Select(static group => $"{group.Key}:{group.Count()}"));
    }

    private static string SafeCollectionTransport(string transport) =>
        transport is CollectionPublicTransport or CollectionBrowserTransport ? transport : "unknown";

    [LoggerMessage(EventId = 1700, EventName = "CollectionShapeCreated", Level = LogLevel.Information,
        Message = "Collection shape created traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion}")]
    private static partial void LogCollectionShapeCreated(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion);

    [LoggerMessage(EventId = 1701, EventName = "CollectionShapeVerified", Level = LogLevel.Information,
        Message = "Collection shape verified traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion}")]
    private static partial void LogCollectionShapeVerified(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion);

    [LoggerMessage(EventId = 1702, EventName = "CollectionShapeRefused", Level = LogLevel.Error,
        Message = "Collection shape refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass} manifestVersion={manifestVersion}")]
    private static partial void LogCollectionShapeRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string objectClass, string manifestVersion);

    [LoggerMessage(EventId = 1703, EventName = "CollectionShapeOwnershipRefused", Level = LogLevel.Error,
        Message = "Collection shape ownership refused traceId={traceId} route={route} outcome={outcome} reason={reason} manifestVersion={manifestVersion}")]
    private static partial void LogCollectionShapeOwnershipRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string manifestVersion);

    [LoggerMessage(EventId = 1710, EventName = "CollectionMutationCommitted", Level = LogLevel.Information,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind} copiesAdded={copiesAdded} copiesRemoved={copiesRemoved} groupSize={groupSize} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionMutationCommitted(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind,
        int copiesAdded, int copiesRemoved, int groupSize, double elapsedMs);

    [LoggerMessage(EventId = 1711, EventName = "CollectionMutationRejected", Level = LogLevel.Information,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind} fields={fields}")]
    private static partial void LogCollectionMutationRejected(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind, string fields);

    [LoggerMessage(EventId = 1712, EventName = "CollectionMutationObserverFailed", Level = LogLevel.Warning,
        Message = "Collection mutation observer traceId={traceId} route={route} outcome={outcome} kind={kind} errorType={errorType}")]
    private static partial void LogCollectionMutationObserverFailed(
        ILogger logger, string traceId, string route, string outcome, string kind, string errorType);

    [LoggerMessage(EventId = 1713, EventName = "CollectionMutationRetried", Level = LogLevel.Information,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind} attempt={attempt} reason={reason}")]
    private static partial void LogCollectionMutationRetried(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind, int attempt, string reason);

    [LoggerMessage(EventId = 1714, EventName = "CollectionMutationRetryExhausted", Level = LogLevel.Warning,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind} attempts={attempts}")]
    private static partial void LogCollectionMutationRetryExhausted(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind, int attempts);

    [LoggerMessage(EventId = 1715, EventName = "CollectionCardNotFound", Level = LogLevel.Information,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind}")]
    private static partial void LogCollectionCardNotFound(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind);

    [LoggerMessage(EventId = 1716, EventName = "CollectionPrintLockBackstopHit", Level = LogLevel.Warning,
        Message = "Collection mutation traceId={traceId} route={route} outcome={outcome} transport={transport} kind={kind}")]
    private static partial void LogCollectionPrintLockBackstopHit(
        ILogger logger, string traceId, string route, string outcome, string transport, string kind);

    [LoggerMessage(EventId = 1720, EventName = "CollectionUnavailableAbsent", Level = LogLevel.Warning,
        Message = "Collection unavailable traceId={traceId} route={route} outcome={outcome} transport={transport} state=absent reason={reason}")]
    private static partial void LogCollectionUnavailableAbsent(
        ILogger logger, string traceId, string route, string outcome, string transport, string reason);

    [LoggerMessage(EventId = 1721, EventName = "CollectionUnavailableIncompatible", Level = LogLevel.Warning,
        Message = "Collection unavailable traceId={traceId} route={route} outcome={outcome} transport={transport} state=incompatible reason={reason}")]
    private static partial void LogCollectionUnavailableIncompatible(
        ILogger logger, string traceId, string route, string outcome, string transport, string reason);

    [LoggerMessage(EventId = 1730, EventName = "CollectionImportPreviewed", Level = LogLevel.Information,
        Message = "Collection import traceId={traceId} route={route} outcome={outcome} rowsRead={rowsRead} importableRows={importableRows} skippedRows={skippedRows} skippedCodes={skippedCodes} fileCodes={fileCodes} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionImportPreviewed(
        ILogger logger, string traceId, string route, string outcome, int rowsRead, int importableRows, int skippedRows,
        string skippedCodes, string fileCodes, double elapsedMs);

    [LoggerMessage(EventId = 1731, EventName = "CollectionImportApplied", Level = LogLevel.Information,
        Message = "Collection import traceId={traceId} route={route} outcome={outcome} rowsRead={rowsRead} importableRows={importableRows} skippedRows={skippedRows} skippedCodes={skippedCodes} copiesAdded={copiesAdded} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionImportApplied(
        ILogger logger, string traceId, string route, string outcome, int rowsRead, int importableRows, int skippedRows,
        string skippedCodes, int copiesAdded, double elapsedMs);

    [LoggerMessage(EventId = 1732, EventName = "CollectionImportRefused", Level = LogLevel.Information,
        Message = "Collection import traceId={traceId} route={route} outcome={outcome} reason={reason} rowsRead={rowsRead} importableRows={importableRows} skippedRows={skippedRows} skippedCodes={skippedCodes} fileCodes={fileCodes} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionImportRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, int rowsRead, int importableRows, int skippedRows,
        string skippedCodes, string fileCodes, double elapsedMs);

    [LoggerMessage(EventId = 1740, EventName = "CollectionAddUndone", Level = LogLevel.Information,
        Message = "Collection add undone traceId={traceId} route={route} outcome={outcome} requestedCopies={requestedCopies} removedCopies={removedCopies} changedCopies={changedCopies} missingCopies={missingCopies} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionAddUndone(
        ILogger logger, string traceId, string route, string outcome, int requestedCopies, int removedCopies, int changedCopies,
        int missingCopies, double elapsedMs);

    [LoggerMessage(EventId = 1741, EventName = "CollectionLookupRefused", Level = LogLevel.Information,
        Message = "Collection lookup traceId={traceId} route={route} outcome={outcome} fields={fields}")]
    private static partial void LogCollectionLookupRefused(
        ILogger logger, string traceId, string route, string outcome, string fields);

    [LoggerMessage(EventId = 1750, EventName = "CollectionExported", Level = LogLevel.Information,
        Message = "Collection export traceId={traceId} route={route} outcome={outcome} format={format} transport={transport} copiesWritten={copiesWritten} copiesLeftOut={copiesLeftOut} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionExported(
        ILogger logger, string traceId, string route, string outcome, string format, string transport, int copiesWritten,
        int copiesLeftOut, double elapsedMs);

    [LoggerMessage(EventId = 1751, EventName = "CollectionExportAborted", Level = LogLevel.Warning,
        Message = "Collection export traceId={traceId} route={route} outcome={outcome} format={format} transport={transport} reason={reason} copiesWritten={copiesWritten} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionExportAborted(
        ILogger logger, string traceId, string route, string outcome, string format, string transport, string reason,
        int copiesWritten, double elapsedMs);

    [LoggerMessage(EventId = 1752, EventName = "CollectionBackupPreviewed", Level = LogLevel.Information,
        Message = "Collection backup traceId={traceId} route={route} outcome={outcome} mode={mode} account={account} ids={ids} copiesRead={copiesRead} copiesToCreate={copiesToCreate} copiesToUpdate={copiesToUpdate} copiesUnchanged={copiesUnchanged} copiesKeptNewer={copiesKeptNewer} copiesSkipped={copiesSkipped} copiesToDelete={copiesToDelete} issueCodes={issueCodes} fileCodes={fileCodes} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionBackupPreviewed(
        ILogger logger, string traceId, string route, string outcome, string mode, string account, string ids, int copiesRead, int copiesToCreate,
        int copiesToUpdate, int copiesUnchanged, int copiesKeptNewer, int copiesSkipped, int copiesToDelete, string issueCodes,
        string fileCodes, double elapsedMs);

    [LoggerMessage(EventId = 1753, EventName = "CollectionBackupApplied", Level = LogLevel.Information,
        Message = "Collection backup traceId={traceId} route={route} outcome={outcome} mode={mode} account={account} ids={ids} copiesCreated={copiesCreated} copiesUpdated={copiesUpdated} copiesDeleted={copiesDeleted} copiesUnchanged={copiesUnchanged} copiesKeptNewer={copiesKeptNewer} copiesSkipped={copiesSkipped} elapsedMs={elapsedMs}")]
    private static partial void LogCollectionBackupApplied(
        ILogger logger, string traceId, string route, string outcome, string mode, string account, string ids, int copiesCreated, int copiesUpdated,
        int copiesDeleted, int copiesUnchanged, int copiesKeptNewer, int copiesSkipped, double elapsedMs);

    [LoggerMessage(EventId = 1754, EventName = "CollectionBackupRefused", Level = LogLevel.Information,
        Message = "Collection backup traceId={traceId} route={route} outcome={outcome} mode={mode} reason={reason}")]
    private static partial void LogCollectionBackupRefused(
        ILogger logger, string traceId, string route, string outcome, string mode, string reason);
}
