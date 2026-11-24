using System.Diagnostics;
using System.Globalization;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The analytics event block, <c>2000</c>–<c>2099</c>:
/// <list type="bullet">
/// <item><c>2000</c>–<c>2009</c>, the shape step: created, verified, refused by object
/// class, and ownership refused.</item>
/// <item><c>2010</c>–<c>2029</c>, snapshot capture and its retry job: captured,
/// deduplicated, failed by stage, skipped while analytics is unavailable, retry enqueued,
/// retry enqueue failed, retry expired, and retry user missing. Each carries the capture
/// source, the outcome, the snapshot date, the group count, and the elapsed time.</item>
/// <item><c>2030</c>–<c>2039</c>, the dashboard: loaded, load failed by stage, and
/// capability denied.</item>
/// <item><c>2040</c>–<c>2049</c>, product events: recorded (categorical fields only),
/// rejected (field keys only), and unavailable.</item>
/// <item><c>2050</c>–<c>2059</c>, product access: lookup outcome, update outcome, and
/// denied.</item>
/// <item><c>2060</c>–<c>2069</c>, usage: a source failed or timed out.</item>
/// <item><c>2070</c>–<c>2079</c>, the <c>grant-analytics</c> command: granted, unchanged,
/// and not found.</item>
/// <item><c>2080</c>–<c>2099</c>, reserved: no event may use them.</item>
/// </list>
/// Every event carries the trace identifier and a fixed outcome. Every other value is a
/// count, a flag, a date, or a token from a closed set that the wrappers enforce. Events never
/// carry an email, card name, set code, collector number, note, print, card, or owner
/// identifier, a monetary amount, an event metadata value, a request body, or connection
/// details. The only identifiers are internal user identifiers: the actor and the affected
/// user of a product-access update, and the user a <c>grant-analytics</c> run changed or
/// found.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The first event id of the analytics block.</summary>
    internal const int AnalyticsFirstEventId = 2000;

    /// <summary>The last event id of the analytics block.</summary>
    internal const int AnalyticsLastEventId = 2099;

    internal const int AnalyticsShapeFirstEventId = 2000;
    internal const int AnalyticsShapeLastEventId = 2009;
    internal const int AnalyticsCaptureFirstEventId = 2010;
    internal const int AnalyticsCaptureLastEventId = 2029;
    internal const int AnalyticsDashboardFirstEventId = 2030;
    internal const int AnalyticsDashboardLastEventId = 2039;
    internal const int AnalyticsProductEventFirstEventId = 2040;
    internal const int AnalyticsProductEventLastEventId = 2049;
    internal const int AnalyticsProductAccessFirstEventId = 2050;
    internal const int AnalyticsProductAccessLastEventId = 2059;
    internal const int AnalyticsUsageFirstEventId = 2060;
    internal const int AnalyticsUsageLastEventId = 2069;
    internal const int AnalyticsGrantFirstEventId = 2070;
    internal const int AnalyticsGrantLastEventId = 2079;

    private const string AnalyticsTraceIdFallback = "analytics";
    private const string AnalyticsNone = "none";

    private static readonly string[] AnalyticsCaptureSources =
        ["collection_create", "collection_update", "collection_delete", "analytics_page"];
    private static readonly string[] AnalyticsCaptureStages =
        ["lock", "read", "collection-unavailable", "write", "cancelled"];
    private static readonly string[] AnalyticsUnavailableStates = ["absent", "incompatible"];
    private static readonly string[] AnalyticsSnapshotStatuses = ["captured", "deduplicated", "present"];
    private static readonly string[] AnalyticsDashboardFailureStages =
        ["absent", "incompatible", "collection-unavailable", "capture-failed", "read"];
    private static readonly string[] AnalyticsEventNames =
    [
        "collection_add_context_selected", "pack_set_selected", "collection_card_created", "repeat_maintenance_saved",
        "value_surface_engaged"
    ];
    private static readonly string[] AnalyticsEventSurfaces =
        ["collection_index", "catalog_index", "card_form", "catalog_show", "card_show"];
    private static readonly string[] AnalyticsDeviceClasses = ["mobile", "tablet", "desktop", "unknown"];
    private static readonly string[] AnalyticsAcquisitionContexts = ["single_card", "pack", "manual"];
    private static readonly string[] AnalyticsValueIntents = ["collection_overview", "highest_value_sort", "card_detail"];
    private static readonly string[] AnalyticsEventRejectionReasons = ["validation", "malformed", "too_large"];
    private static readonly string[] AnalyticsEventFieldKeys =
    [
        "body", "eventName", "surface", "deviceClass", "acquisitionContext", "valueIntent", "metadata", "metadata.from",
        "metadata.setCode", "metadata.cardId", "metadata.catalogPrintId", "metadata.quantity", "metadata.saveMode",
        "metadata.sort"
    ];
    private static readonly string[] AnalyticsLookupOutcomes = ["found", "not_found", "invalid"];
    private static readonly string[] AnalyticsAccessUpdateOutcomes =
        ["updated", "unchanged", "unknown_product_tier", "final_administrator", "user_not_found", "invalid"];
    private static readonly string[] AnalyticsProductTiers = ["free", "premium"];
    private static readonly string[] AnalyticsProductAccessOperations = ["lookup", "update"];
    private static readonly string[] AnalyticsUsageSources = ["product_events", "analytics_snapshots"];
    private static readonly string[] AnalyticsUsageFailures = ["failed", "timed_out"];

    private static string AnalyticsTraceId => Activity.Current?.Id ?? AnalyticsTraceIdFallback;

    public static void AnalyticsShapeCreated(ILogger logger, string manifestVersion, double elapsedMs)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogAnalyticsShapeCreated(logger, LifecycleTraceId, "migrate", "created", safeVersion, elapsedMs);
    }

    public static void AnalyticsShapeVerified(ILogger logger, string manifestVersion, double elapsedMs)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogAnalyticsShapeVerified(logger, LifecycleTraceId, "migrate", "verified", safeVersion, elapsedMs);
    }

    /// <summary>A partial table set or a mismatch, by object class and the expected manifest version.</summary>
    public static void AnalyticsShapeRefused(
        ILogger logger,
        string reason,
        string objectClass,
        string manifestVersion,
        double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeObjectClass = SafeToken(objectClass, "unknown");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogAnalyticsShapeRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            safeObjectClass,
            safeVersion,
            elapsedMs);
    }

    /// <summary>
    /// The preflight found an analytics table the migration role does not own, or it may
    /// neither own nor reference <c>users</c> for a create.
    /// </summary>
    public static void AnalyticsShapeOwnershipRefused(ILogger logger, string reason, string manifestVersion, double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogAnalyticsShapeOwnershipRefused(logger, LifecycleTraceId, "migrate", "refused", safeReason, safeVersion, elapsedMs);
    }

    /// <summary>A capture inserted the day's header.</summary>
    public static void AnalyticsSnapshotCaptured(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotCaptured(logger, traceId, "analytics_capture", "captured", safeSource, date, groupCount, elapsedMs);
    }

    /// <summary>A capture refreshed the day's existing header in place.</summary>
    public static void AnalyticsSnapshotDeduplicated(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotDeduplicated(
            logger,
            traceId,
            "analytics_capture",
            "deduplicated",
            safeSource,
            date,
            groupCount,
            elapsedMs);
    }

    /// <summary>
    /// A capture rolled back at <paramref name="stage"/> (<c>lock</c>, <c>read</c>,
    /// <c>collection-unavailable</c>, <c>write</c>, or <c>cancelled</c>). Only the exception
    /// type name is kept; <paramref name="groupCount"/> is <c>0</c> before the read.
    /// </summary>
    public static void AnalyticsSnapshotCaptureFailed(
        ILogger logger,
        string source,
        string stage,
        DateOnly snapshotDate,
        int groupCount,
        string errorType,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var safeStage = OneOf(stage, AnalyticsCaptureStages);
        var date = SnapshotDateText(snapshotDate);
        var safeErrorType = ErrorTypeToken(errorType);
        LogAnalyticsSnapshotCaptureFailed(
            logger,
            traceId,
            "analytics_capture",
            "failed",
            safeSource,
            safeStage,
            date,
            groupCount,
            safeErrorType,
            elapsedMs);
    }

    /// <summary>A post-mutation capture skipped because analytics is unavailable, by state.</summary>
    public static void AnalyticsSnapshotCaptureSkipped(
        ILogger logger,
        string source,
        string state,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var safeState = OneOf(state, AnalyticsUnavailableStates);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotCaptureSkipped(
            logger,
            traceId,
            "analytics_capture",
            "skipped",
            safeSource,
            safeState,
            date,
            groupCount,
            elapsedMs);
    }

    /// <summary>A failed post-mutation capture enqueued, or shared, the day's retry job.</summary>
    public static void AnalyticsSnapshotRetryEnqueued(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotRetryEnqueued(logger, traceId, "analytics_capture", "enqueued", safeSource, date, groupCount, elapsedMs);
    }

    /// <summary>The retry job could not be enqueued; the mutation stands. Only the exception type name is kept.</summary>
    public static void AnalyticsSnapshotRetryEnqueueFailed(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        string errorType,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        var safeErrorType = ErrorTypeToken(errorType);
        LogAnalyticsSnapshotRetryEnqueueFailed(
            logger,
            traceId,
            "analytics_capture",
            "enqueue_failed",
            safeSource,
            date,
            groupCount,
            safeErrorType,
            elapsedMs);
    }

    /// <summary>A retry ran after its snapshot date and completed without capturing.</summary>
    public static void AnalyticsSnapshotRetryExpired(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotRetryExpired(logger, traceId, "analytics_capture", "expired", safeSource, date, groupCount, elapsedMs);
    }

    /// <summary>A retry found its user gone and completed without capturing.</summary>
    public static void AnalyticsSnapshotRetryUserMissing(
        ILogger logger,
        string source,
        DateOnly snapshotDate,
        int groupCount,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeSource = OneOf(source, AnalyticsCaptureSources);
        var date = SnapshotDateText(snapshotDate);
        LogAnalyticsSnapshotRetryUserMissing(
            logger,
            traceId,
            "analytics_capture",
            "user-missing",
            safeSource,
            date,
            groupCount,
            elapsedMs);
    }

    /// <summary>A dashboard answered, by its snapshot status and history length.</summary>
    public static void AnalyticsDashboardLoaded(ILogger logger, string snapshotStatus, int historyLength, double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeStatus = OneOf(snapshotStatus, AnalyticsSnapshotStatuses);
        LogAnalyticsDashboardLoaded(logger, traceId, "analytics_dashboard", "loaded", safeStatus, historyLength, elapsedMs);
    }

    /// <summary>
    /// A dashboard load failed at <paramref name="stage"/>: <c>absent</c> or
    /// <c>incompatible</c> (the gate), <c>collection-unavailable</c> or <c>capture-failed</c>
    /// (the load capture), or <c>read</c>.
    /// </summary>
    public static void AnalyticsDashboardLoadFailed(ILogger logger, string stage, double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeStage = OneOf(stage, AnalyticsDashboardFailureStages);
        LogAnalyticsDashboardLoadFailed(logger, traceId, "analytics_dashboard", "failed", safeStage, elapsedMs);
    }

    /// <summary>A signed-in caller without the analytics capability was refused the dashboard.</summary>
    public static void AnalyticsCapabilityDenied(ILogger logger)
    {
        var traceId = AnalyticsTraceId;
        LogAnalyticsCapabilityDenied(logger, traceId, "analytics_dashboard", "denied");
    }

    /// <summary>An event stored, by its normalized categorical fields only; an absent context or intent is <c>none</c>.</summary>
    public static void AnalyticsProductEventRecorded(
        ILogger logger,
        string eventName,
        string surface,
        string deviceClass,
        string? acquisitionContext,
        string? valueIntent,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = AnalyticsTraceId;
        var safeEventName = OneOf(eventName, AnalyticsEventNames);
        var safeSurface = OneOf(surface, AnalyticsEventSurfaces);
        var safeDeviceClass = OneOf(deviceClass, AnalyticsDeviceClasses);
        var safeContext = OptionalOneOf(acquisitionContext, AnalyticsAcquisitionContexts);
        var safeIntent = OptionalOneOf(valueIntent, AnalyticsValueIntents);
        LogAnalyticsProductEventRecorded(
            logger,
            traceId,
            "analytics_events",
            "recorded",
            safeEventName,
            safeSurface,
            safeDeviceClass,
            safeContext,
            safeIntent,
            elapsedMs);
    }

    /// <summary>
    /// An event refused, by <paramref name="reason"/> (<c>validation</c>, <c>malformed</c>,
    /// or <c>too_large</c>) and its failing wire field keys only; nothing was stored.
    /// </summary>
    public static void AnalyticsProductEventRejected(
        ILogger logger,
        string reason,
        IEnumerable<string> fieldKeys,
        double elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(fieldKeys);

        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var traceId = AnalyticsTraceId;
        var safeReason = OneOf(reason, AnalyticsEventRejectionReasons);
        var safeFields = string.Join(
            ',',
            fieldKeys.Select(static key => OneOf(key, AnalyticsEventFieldKeys)).Distinct().Order(StringComparer.Ordinal));
        LogAnalyticsProductEventRejected(logger, traceId, "analytics_events", "rejected", safeReason, safeFields, elapsedMs);
    }

    /// <summary>An event refused because analytics is unavailable, by state.</summary>
    public static void AnalyticsProductEventsUnavailable(ILogger logger, string state, double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeState = OneOf(state, AnalyticsUnavailableStates);
        LogAnalyticsProductEventsUnavailable(logger, traceId, "analytics_events", "unavailable", safeState, elapsedMs);
    }

    /// <summary>A console product-access lookup, by outcome (<c>found</c>, <c>not_found</c>, or <c>invalid</c>); never the email.</summary>
    public static void AnalyticsProductAccessLookedUp(ILogger logger, string outcome, double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeOutcome = OneOf(outcome, AnalyticsLookupOutcomes);
        LogAnalyticsProductAccessLookedUp(logger, traceId, "admin_product_access", safeOutcome, elapsedMs);
    }

    /// <summary>
    /// A console product-access update: the actor's and the affected user's internal
    /// identifiers (the affected one <see langword="null"/> for a malformed identifier), the
    /// resulting tier and administrator status, whether the actor removed their own
    /// administrator status, and the outcome; never an email.
    /// </summary>
    public static void AnalyticsProductAccessUpdated(
        ILogger logger,
        string outcome,
        Guid actorUserId,
        Guid? userId,
        string productTier,
        bool isAdministrator,
        bool actorAdministratorRemoved,
        double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeOutcome = OneOf(outcome, AnalyticsAccessUpdateOutcomes);
        var safeTier = OneOf(productTier, AnalyticsProductTiers);
        LogAnalyticsProductAccessUpdated(
            logger,
            traceId,
            "admin_product_access",
            safeOutcome,
            actorUserId,
            userId,
            safeTier,
            isAdministrator,
            actorAdministratorRemoved,
            elapsedMs);
    }

    /// <summary>A caller who is not an internal administrator was refused a product-access operation.</summary>
    public static void AnalyticsProductAccessDenied(ILogger logger, string operation)
    {
        var traceId = AnalyticsTraceId;
        var safeOperation = OneOf(operation, AnalyticsProductAccessOperations);
        LogAnalyticsProductAccessDenied(logger, traceId, "admin_product_access", "denied", safeOperation);
    }

    /// <summary>
    /// A usage source (<c>product_events</c> or <c>analytics_snapshots</c>) that threw
    /// (<c>failed</c>) or did not answer in time (<c>timed_out</c>); the section renders degraded.
    /// </summary>
    public static void AnalyticsUsageSourceFailed(ILogger logger, string source, string outcome, double elapsedMs)
    {
        var traceId = AnalyticsTraceId;
        var safeOutcome = OneOf(outcome, AnalyticsUsageFailures);
        var safeSource = OneOf(source, AnalyticsUsageSources);
        LogAnalyticsUsageSourceFailed(logger, traceId, "admin_analytics_usage", safeOutcome, safeSource, elapsedMs);
    }

    /// <summary><c>grant-analytics</c> set the user's tier to premium.</summary>
    public static void AnalyticsGrantGranted(ILogger logger, Guid userId, double elapsedMs)
    {
        LogAnalyticsGrantGranted(logger, LifecycleTraceId, "grant_analytics", "granted", userId, elapsedMs);
    }

    /// <summary><c>grant-analytics</c> found the user already premium and wrote nothing.</summary>
    public static void AnalyticsGrantUnchanged(ILogger logger, Guid userId, double elapsedMs)
    {
        LogAnalyticsGrantUnchanged(logger, LifecycleTraceId, "grant_analytics", "unchanged", userId, elapsedMs);
    }

    /// <summary><c>grant-analytics</c> found no user with the email and wrote nothing; the email is not logged.</summary>
    public static void AnalyticsGrantUserNotFound(ILogger logger, double elapsedMs)
    {
        LogAnalyticsGrantUserNotFound(logger, LifecycleTraceId, "grant_analytics", "user_not_found", elapsedMs);
    }

    private static string OptionalOneOf(string? value, string[] allowed) =>
        value is null ? AnalyticsNone : OneOf(value, allowed);

    private static string SnapshotDateText(DateOnly snapshotDate) =>
        snapshotDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // A CLR type name is letters, digits, underscores, and a generic arity suffix; anything
    // else is not a type name and is dropped.
    private static string ErrorTypeToken(string errorType) =>
        errorType.Length is > 0 and <= 128 && errorType.All(static character => char.IsAsciiLetterOrDigit(character) || character is '_' or '`')
            ? errorType
            : "unknown";

    [LoggerMessage(EventId = 2000, EventName = "AnalyticsShapeCreated", Level = LogLevel.Information,
        Message = "Analytics shape created traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsShapeCreated(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2001, EventName = "AnalyticsShapeVerified", Level = LogLevel.Information,
        Message = "Analytics shape verified traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsShapeVerified(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2002, EventName = "AnalyticsShapeRefused", Level = LogLevel.Error,
        Message = "Analytics shape refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsShapeRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string objectClass,
        string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2003, EventName = "AnalyticsShapeOwnershipRefused", Level = LogLevel.Error,
        Message = "Analytics shape ownership refused traceId={traceId} route={route} outcome={outcome} reason={reason} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsShapeOwnershipRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2010, EventName = "AnalyticsSnapshotCaptured", Level = LogLevel.Information,
        Message = "Analytics snapshot captured traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotCaptured(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2011, EventName = "AnalyticsSnapshotDeduplicated", Level = LogLevel.Information,
        Message = "Analytics snapshot refreshed traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotDeduplicated(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2012, EventName = "AnalyticsSnapshotCaptureFailed", Level = LogLevel.Warning,
        Message = "Analytics snapshot capture failed traceId={traceId} route={route} outcome={outcome} source={source} stage={stage} snapshotDate={snapshotDate} groupCount={groupCount} errorType={errorType} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotCaptureFailed(
        ILogger logger, string traceId, string route, string outcome, string source, string stage, string snapshotDate,
        int groupCount, string errorType, double elapsedMs);

    [LoggerMessage(EventId = 2013, EventName = "AnalyticsSnapshotCaptureSkipped", Level = LogLevel.Warning,
        Message = "Analytics snapshot capture skipped traceId={traceId} route={route} outcome={outcome} source={source} state={state} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotCaptureSkipped(
        ILogger logger, string traceId, string route, string outcome, string source, string state, string snapshotDate,
        int groupCount, double elapsedMs);

    [LoggerMessage(EventId = 2014, EventName = "AnalyticsSnapshotRetryEnqueued", Level = LogLevel.Information,
        Message = "Analytics snapshot retry enqueued traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotRetryEnqueued(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2015, EventName = "AnalyticsSnapshotRetryEnqueueFailed", Level = LogLevel.Error,
        Message = "Analytics snapshot retry enqueue failed traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} errorType={errorType} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotRetryEnqueueFailed(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        string errorType, double elapsedMs);

    [LoggerMessage(EventId = 2016, EventName = "AnalyticsSnapshotRetryExpired", Level = LogLevel.Information,
        Message = "Analytics snapshot retry expired traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotRetryExpired(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2017, EventName = "AnalyticsSnapshotRetryUserMissing", Level = LogLevel.Information,
        Message = "Analytics snapshot retry user missing traceId={traceId} route={route} outcome={outcome} source={source} snapshotDate={snapshotDate} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsSnapshotRetryUserMissing(
        ILogger logger, string traceId, string route, string outcome, string source, string snapshotDate, int groupCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2030, EventName = "AnalyticsDashboardLoaded", Level = LogLevel.Information,
        Message = "Analytics dashboard loaded traceId={traceId} route={route} outcome={outcome} snapshotStatus={snapshotStatus} historyLength={historyLength} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsDashboardLoaded(
        ILogger logger, string traceId, string route, string outcome, string snapshotStatus, int historyLength,
        double elapsedMs);

    [LoggerMessage(EventId = 2031, EventName = "AnalyticsDashboardLoadFailed", Level = LogLevel.Warning,
        Message = "Analytics dashboard load failed traceId={traceId} route={route} outcome={outcome} stage={stage} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsDashboardLoadFailed(
        ILogger logger, string traceId, string route, string outcome, string stage, double elapsedMs);

    [LoggerMessage(EventId = 2032, EventName = "AnalyticsCapabilityDenied", Level = LogLevel.Information,
        Message = "Analytics capability denied traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogAnalyticsCapabilityDenied(ILogger logger, string traceId, string route, string outcome);

    [LoggerMessage(EventId = 2040, EventName = "AnalyticsProductEventRecorded", Level = LogLevel.Information,
        Message = "Analytics product event recorded traceId={traceId} route={route} outcome={outcome} eventName={eventName} surface={surface} deviceClass={deviceClass} acquisitionContext={acquisitionContext} valueIntent={valueIntent} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsProductEventRecorded(
        ILogger logger, string traceId, string route, string outcome, string eventName, string surface, string deviceClass,
        string acquisitionContext, string valueIntent, double elapsedMs);

    [LoggerMessage(EventId = 2041, EventName = "AnalyticsProductEventRejected", Level = LogLevel.Information,
        Message = "Analytics product event rejected traceId={traceId} route={route} outcome={outcome} reason={reason} fieldKeys={fieldKeys} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsProductEventRejected(
        ILogger logger, string traceId, string route, string outcome, string reason, string fieldKeys, double elapsedMs);

    [LoggerMessage(EventId = 2042, EventName = "AnalyticsProductEventsUnavailable", Level = LogLevel.Warning,
        Message = "Analytics product events unavailable traceId={traceId} route={route} outcome={outcome} state={state} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsProductEventsUnavailable(
        ILogger logger, string traceId, string route, string outcome, string state, double elapsedMs);

    [LoggerMessage(EventId = 2050, EventName = "AnalyticsProductAccessLookedUp", Level = LogLevel.Information,
        Message = "Analytics product access lookup traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsProductAccessLookedUp(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);

    [LoggerMessage(EventId = 2051, EventName = "AnalyticsProductAccessUpdated", Level = LogLevel.Information,
        Message = "Analytics product access update traceId={traceId} route={route} outcome={outcome} actorUserId={actorUserId} userId={userId} productTier={productTier} isAdministrator={isAdministrator} actorAdministratorRemoved={actorAdministratorRemoved} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsProductAccessUpdated(
        ILogger logger, string traceId, string route, string outcome, Guid actorUserId, Guid? userId, string productTier,
        bool isAdministrator, bool actorAdministratorRemoved, double elapsedMs);

    [LoggerMessage(EventId = 2052, EventName = "AnalyticsProductAccessDenied", Level = LogLevel.Information,
        Message = "Analytics product access denied traceId={traceId} route={route} outcome={outcome} operation={operation}")]
    private static partial void LogAnalyticsProductAccessDenied(
        ILogger logger, string traceId, string route, string outcome, string operation);

    [LoggerMessage(EventId = 2060, EventName = "AnalyticsUsageSourceFailed", Level = LogLevel.Warning,
        Message = "Analytics usage source failed traceId={traceId} route={route} outcome={outcome} source={source} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsUsageSourceFailed(
        ILogger logger, string traceId, string route, string outcome, string source, double elapsedMs);

    [LoggerMessage(EventId = 2070, EventName = "AnalyticsGrantGranted", Level = LogLevel.Information,
        Message = "Analytics grant traceId={traceId} route={route} outcome={outcome} userId={userId} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsGrantGranted(
        ILogger logger, string traceId, string route, string outcome, Guid userId, double elapsedMs);

    [LoggerMessage(EventId = 2071, EventName = "AnalyticsGrantUnchanged", Level = LogLevel.Information,
        Message = "Analytics grant traceId={traceId} route={route} outcome={outcome} userId={userId} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsGrantUnchanged(
        ILogger logger, string traceId, string route, string outcome, Guid userId, double elapsedMs);

    [LoggerMessage(EventId = 2072, EventName = "AnalyticsGrantUserNotFound", Level = LogLevel.Warning,
        Message = "Analytics grant traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogAnalyticsGrantUserNotFound(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);
}
