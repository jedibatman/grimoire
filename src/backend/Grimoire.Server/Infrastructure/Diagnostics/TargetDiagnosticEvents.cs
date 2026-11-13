namespace Grimoire.Server.Infrastructure.Diagnostics;

internal static partial class TargetDiagnosticEvents
{
    private const string LifecycleTraceId = "lifecycle";

    [LoggerMessage(
        EventId = 1000,
        EventName = "RequestCompleted",
        Level = LogLevel.Information,
        Message = "Request completed traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState}")]
    public static partial void RequestCompleted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState);

    [LoggerMessage(
        EventId = 1001,
        EventName = "RequestFailed",
        Level = LogLevel.Warning,
        Message = "Request failed traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState}")]
    public static partial void RequestFailed(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState);

    [LoggerMessage(
        EventId = 1100,
        EventName = "TargetStarted",
        Level = LogLevel.Information,
        Message = "Target lifecycle traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState}")]
    public static partial void TargetStarted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState);

    [LoggerMessage(
        EventId = 1101,
        EventName = "TargetStopping",
        Level = LogLevel.Information,
        Message = "Target lifecycle traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState}")]
    public static partial void TargetStopping(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState);

    public static void PlatformMigrationCompleted(ILogger logger)
    {
        LogPlatformMigrationCompleted(
            logger,
            LifecycleTraceId,
            "migrate",
            "completed",
            0,
            null);
    }

    public static void PlatformWebPrivilegesGranted(
        ILogger logger,
        string webRole,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeWebRole = SafeToken(webRole, "invalid");

        LogPlatformWebPrivilegesGranted(
            logger,
            LifecycleTraceId,
            "migrate_grant_web",
            "completed",
            elapsedMs,
            safeWebRole);
    }

    public static void PlatformWebRoleNotConfigured(ILogger logger)
    {
        LogPlatformWebRoleNotConfigured(
            logger,
            LifecycleTraceId,
            "migrate_grant_web",
            "skipped",
            "Target:Platform:WebRole");
    }

    public static void LegacyInspectionRecorded(
        ILogger logger,
        string manifestVersion,
        string catalogState,
        string? connectionIdentity)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeCatalogState = SafeToken(catalogState, "unknown");
        var safeManifestVersion = SafeToken(manifestVersion, "unknown");
        var safeConnectionIdentity = SafeConnectionIdentity(connectionIdentity);

        LogLegacyInspectionRecorded(
            logger,
            LifecycleTraceId,
            "inspect_legacy",
            "recorded",
            0,
            safeCatalogState,
            safeManifestVersion,
            safeConnectionIdentity);
    }

    public static void LegacyInspectionRefused(
        ILogger logger,
        string manifestVersion,
        string catalogState,
        string? connectionIdentity,
        string objectClass,
        string reason)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeManifestVersion = SafeToken(manifestVersion, "unknown");
        var safeCatalogState = SafeToken(catalogState, "unknown");
        var safeConnectionIdentity = SafeConnectionIdentity(connectionIdentity);
        var safeObjectClass = SafeToken(objectClass, "none");
        var safeReason = SafeToken(reason, "inspection_refused");

        LogLegacyInspectionRefused(
            logger,
            LifecycleTraceId,
            "inspect_legacy",
            "refused",
            0,
            safeCatalogState,
            safeManifestVersion,
            safeConnectionIdentity,
            safeObjectClass,
            safeReason);
    }

    public static void PlatformReadinessProbeFailed(ILogger logger, string reason)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeReason = SafeToken(reason, "target_readiness_probe_failed");

        LogPlatformReadinessProbeFailed(
            logger,
            LifecycleTraceId,
            "health_ready",
            "failed",
            0,
            null,
            safeReason);
    }

    [LoggerMessage(
        EventId = 1200,
        EventName = "PlatformMigrationCompleted",
        Level = LogLevel.Information,
        Message = "Platform lifecycle traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState}")]
    private static partial void LogPlatformMigrationCompleted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState);

    [LoggerMessage(
        EventId = 1202,
        EventName = "PlatformWebPrivilegesGranted",
        Level = LogLevel.Information,
        Message = "Platform web privileges traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} webRole={webRole}")]
    private static partial void LogPlatformWebPrivilegesGranted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string webRole);

    [LoggerMessage(
        EventId = 1203,
        EventName = "PlatformWebRoleNotConfigured",
        Level = LogLevel.Warning,
        Message = "Platform web privileges traceId={traceId} route={route} outcome={outcome} setting={setting} is unset; migrate granted the web role nothing")]
    private static partial void LogPlatformWebRoleNotConfigured(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string setting);

    [LoggerMessage(
        EventId = 1201,
        EventName = "PlatformReadinessProbeFailed",
        Level = LogLevel.Warning,
        Message = "Platform readiness traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState} reason={reason}")]
    private static partial void LogPlatformReadinessProbeFailed(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState,
        string reason);

    [LoggerMessage(
        EventId = 1300,
        EventName = "LegacyInspectionRecorded",
        Level = LogLevel.Information,
        Message = "Legacy inspection traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState} manifestVersion={manifestVersion} connectionIdentity={connectionIdentity}")]
    private static partial void LogLegacyInspectionRecorded(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string catalogState,
        string manifestVersion,
        string connectionIdentity);

    [LoggerMessage(
        EventId = 1301,
        EventName = "LegacyInspectionRefused",
        Level = LogLevel.Warning,
        Message = "Legacy inspection traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} catalogState={catalogState} manifestVersion={manifestVersion} connectionIdentity={connectionIdentity} objectClass={objectClass} reason={reason}")]
    private static partial void LogLegacyInspectionRefused(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string? catalogState,
        string manifestVersion,
        string connectionIdentity,
        string objectClass,
        string reason);

    private static string SafeToken(string value, string fallback)
    {
        return value.Length is > 0 and <= 64 &&
               value.All(static character =>
                   character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
            ? value
            : fallback;
    }

    private static string SafeConnectionIdentity(string? value)
    {
        return value is { Length: 64 } && value.All(static character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? value
            : "none";
    }
}
