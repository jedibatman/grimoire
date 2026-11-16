using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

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

    /// <summary>The fixed route token of a runtime mode.</summary>
    public static string RouteFor(TargetRuntimeMode mode)
    {
        return mode switch
        {
            TargetRuntimeMode.Migrate => "migrate",
            TargetRuntimeMode.InspectLegacy => "inspect_legacy",
            TargetRuntimeMode.InspectLegacyIdentity => "inspect_legacy_identity",
            TargetRuntimeMode.PromoteAdmin => "promote_admin",
            _ => "web"
        };
    }

    public static void TargetDatabaseGuardFallback(ILogger logger, string connectionName)
    {
        var connection = connectionName switch
        {
            PersistenceConfiguration.LegacyCatalogConnectionName => "legacy_catalog",
            PersistenceConfiguration.LegacyIdentityInspectionConnectionName =>
                "legacy_identity_inspection",
            _ => "unknown"
        };

        LogTargetDatabaseGuardFallback(
            logger,
            LifecycleTraceId,
            "target_database_guard",
            "name_comparison",
            connection);
    }

    public static void TargetDatabaseRefused(
        ILogger logger,
        string route,
        string reason,
        string objectClass)
    {
        LogTargetDatabaseRefused(
            logger,
            LifecycleTraceId,
            SafeToken(route, "unknown"),
            "refused",
            SafeToken(reason, "target_database_refused"),
            SafeToken(objectClass, "unknown"));
    }

    public static void TargetReadinessGateOpened(ILogger logger)
    {
        LogTargetReadinessGateOpened(logger, LifecycleTraceId, "readiness_gate", "opened");
    }

    public static void TargetReadinessPending(ILogger logger, string reason)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeReason = SafeToken(reason, "unknown");
        LogTargetReadinessPending(
            logger,
            LifecycleTraceId,
            "readiness_gate",
            "pending",
            safeReason);
    }

    public static void TargetMarkerStamped(ILogger logger, TargetMigrationIntent intent)
    {
        var outcome = intent switch
        {
            TargetMigrationIntent.Create => "created",
            TargetMigrationIntent.Adopt => "adopted",
            TargetMigrationIntent.Restamp => "restamped",
            _ => "verified"
        };

        LogTargetMarkerStamped(logger, LifecycleTraceId, "migrate_marker", outcome);
    }

    public static void TargetCredentialsProvisioned(ILogger logger, int provisioned)
    {
        LogTargetCredentialsProvisioned(
            logger,
            LifecycleTraceId,
            "migrate_credentials",
            provisioned == 0 ? "unchanged" : "provisioned",
            provisioned);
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

    // Event 1203 (PlatformWebRoleNotConfigured) is retired: a missing web role is now
    // the process failure target_migration_web_role_missing (event 1900).

    [LoggerMessage(
        EventId = 1204,
        EventName = "TargetDatabaseGuardFallback",
        Level = LogLevel.Warning,
        Message = "Target database guard traceId={traceId} route={route} outcome={outcome} connection={connection}: the legacy connection's server identity is unreadable, so host, port, and database name were compared instead")]
    private static partial void LogTargetDatabaseGuardFallback(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string connection);

    [LoggerMessage(
        EventId = 1205,
        EventName = "TargetDatabaseRefused",
        Level = LogLevel.Error,
        Message = "Target database refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass}")]
    private static partial void LogTargetDatabaseRefused(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string reason,
        string objectClass);

    [LoggerMessage(
        EventId = 1206,
        EventName = "TargetReadinessGateOpened",
        Level = LogLevel.Information,
        Message = "Target readiness traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogTargetReadinessGateOpened(
        ILogger logger,
        string traceId,
        string route,
        string outcome);

    [LoggerMessage(
        EventId = 1207,
        EventName = "TargetReadinessPending",
        Level = LogLevel.Information,
        Message = "Target readiness traceId={traceId} route={route} outcome={outcome} reason={reason}")]
    private static partial void LogTargetReadinessPending(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string reason);

    [LoggerMessage(
        EventId = 1208,
        EventName = "TargetMarkerStamped",
        Level = LogLevel.Information,
        Message = "Target database marker traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogTargetMarkerStamped(
        ILogger logger,
        string traceId,
        string route,
        string outcome);

    [LoggerMessage(
        EventId = 1209,
        EventName = "TargetCredentialsProvisioned",
        Level = LogLevel.Information,
        Message = "Target credentials traceId={traceId} route={route} outcome={outcome} provisioned={provisioned}")]
    private static partial void LogTargetCredentialsProvisioned(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        int provisioned);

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

    /// <summary>
    /// The single <c>inspect-legacy-identity</c> event: the manifest outcome, the
    /// mismatched object class, and aggregate counts (null when the shape mismatches).
    /// It carries no email, hash, subject, claim, provider name, or connection string.
    /// </summary>
    public static void LegacyIdentityInspected(
        ILogger logger,
        LegacyIdentityShapeComparison comparison,
        LegacyIdentityInventory? inventory,
        string? connectionIdentity)
    {
        ArgumentNullException.ThrowIfNull(comparison);

        var level = comparison.Matches ? LogLevel.Information : LogLevel.Warning;
        if (!logger.IsEnabled(level))
        {
            return;
        }

        var safeManifestVersion = SafeToken(comparison.ManifestVersion, "unknown");
        var safeObjectClass = comparison.Matches
            ? "none"
            : SafeToken(comparison.MismatchedObjectClass ?? "unknown", "unknown");
        var safeConnectionIdentity = SafeConnectionIdentity(connectionIdentity);

        LogLegacyIdentityInspected(
            logger,
            level,
            LifecycleTraceId,
            "inspect_legacy_identity",
            comparison.Matches ? "matched" : "mismatched",
            0,
            safeManifestVersion,
            safeObjectClass,
            safeConnectionIdentity,
            inventory?.Users,
            inventory?.ConfirmedUsers,
            inventory?.Administrators,
            inventory?.FreeTierUsers,
            inventory?.PremiumTierUsers,
            inventory?.NullPasswords,
            inventory?.BcryptCost04To09,
            inventory?.BcryptCost10To11,
            inventory?.BcryptCost12,
            inventory?.BcryptCost13To31,
            inventory?.OtherPasswords,
            inventory?.ExternalIdentities,
            inventory?.DistinctProviders,
            inventory?.DuplicateCaseFoldedEmails,
            inventory?.DuplicateIssuerSubjects);
    }

    [LoggerMessage(
        EventId = 1310,
        EventName = "LegacyIdentityInspected",
        Message = "Legacy identity inspection traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs} manifestVersion={manifestVersion} objectClass={objectClass} connectionIdentity={connectionIdentity} users={users} confirmedUsers={confirmedUsers} administrators={administrators} freeTierUsers={freeTierUsers} premiumTierUsers={premiumTierUsers} nullPasswords={nullPasswords} bcryptCost04To09={bcryptCost04To09} bcryptCost10To11={bcryptCost10To11} bcryptCost12={bcryptCost12} bcryptCost13To31={bcryptCost13To31} otherPasswords={otherPasswords} externalIdentities={externalIdentities} distinctProviders={distinctProviders} duplicateCaseFoldedEmails={duplicateCaseFoldedEmails} duplicateIssuerSubjects={duplicateIssuerSubjects}")]
    private static partial void LogLegacyIdentityInspected(
        ILogger logger,
        LogLevel level,
        string traceId,
        string route,
        string outcome,
        double elapsedMs,
        string manifestVersion,
        string objectClass,
        string connectionIdentity,
        long? users,
        long? confirmedUsers,
        long? administrators,
        long? freeTierUsers,
        long? premiumTierUsers,
        long? nullPasswords,
        long? bcryptCost04To09,
        long? bcryptCost10To11,
        long? bcryptCost12,
        long? bcryptCost13To31,
        long? otherPasswords,
        long? externalIdentities,
        long? distinctProviders,
        long? duplicateCaseFoldedEmails,
        long? duplicateIssuerSubjects);

    /// <summary>
    /// The logger category of identity events (design Decision 17). Each event records
    /// only a fixed event ID, an outcome token, and where relevant the internal user ID
    /// and a fixed method token; never an email, subject, token, code, cookie, password,
    /// hash, claim, or key material.
    /// </summary>
    public const string IdentityCategory = "Grimoire.Server.Identity";

    public static void AccessRequested(ILogger logger, string outcome, Guid? userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        LogAccessRequested(logger, LifecycleTraceId, "account_access_request", safeOutcome, userId);
    }

    public static void MagicLinkConsumed(ILogger logger, string outcome, Guid? userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        LogMagicLinkConsumed(logger, LifecycleTraceId, "account_magic_link", safeOutcome, userId);
    }

    public static void SessionIssued(ILogger logger, Guid userId, string method)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeMethod = SafeMethod(method);
        LogSessionIssued(logger, LifecycleTraceId, "account_session", "issued", userId, safeMethod);
    }

    public static void SessionReissued(ILogger logger, Guid userId)
    {
        LogSessionReissued(logger, LifecycleTraceId, "account_session", "reissued", userId);
    }

    public static void SessionEnded(ILogger logger, Guid? userId)
    {
        LogSessionEnded(logger, LifecycleTraceId, "account_session", "ended", userId);
    }

    public static void IdentityRateLimited(ILogger logger, string policy)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeRoute = SafeToken(policy.Replace('-', '_'), "unknown");
        LogIdentityRateLimited(logger, LifecycleTraceId, safeRoute, "rate_limited");
    }

    public static void AccountMailUndelivered(ILogger logger)
    {
        LogAccountMailUndelivered(logger, LifecycleTraceId, "account_mail", "undelivered");
    }

    public static void SessionsPruned(ILogger logger, int sessions, int oneTimeTokens)
    {
        LogSessionsPruned(logger, LogLevel.Information, LifecycleTraceId, "account_pruning", "completed", sessions, oneTimeTokens);
    }

    /// <summary>
    /// A session pruning run that failed: a warning with the fixed outcome <c>failed</c>
    /// and zero counts, never the exception or its message. The next run retries.
    /// </summary>
    public static void SessionsPruneFailed(ILogger logger)
    {
        LogSessionsPruned(logger, LogLevel.Warning, LifecycleTraceId, "account_pruning", "failed", 0, 0);
    }

    public static void PasswordSignIn(ILogger logger, string outcome, Guid? userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        LogPasswordSignIn(logger, LifecycleTraceId, "account_password_session", safeOutcome, userId);
    }

    public static void PasswordReplaced(ILogger logger, Guid userId)
    {
        LogPasswordReplaced(logger, LifecycleTraceId, "account_password", "replaced", userId);
    }

    public static void EmailChange(ILogger logger, string outcome, Guid userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        LogEmailChange(logger, LifecycleTraceId, "account_email_change", safeOutcome, userId);
    }

    public static void LocaleChanged(ILogger logger, Guid userId)
    {
        LogLocaleChanged(logger, LifecycleTraceId, "account_locale", "changed", userId);
    }

    [LoggerMessage(
        EventId = 1400,
        EventName = "AccountAccessRequested",
        Level = LogLevel.Information,
        Message = "Account access request traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogAccessRequested(ILogger logger, string traceId, string route, string outcome, Guid? userId);

    [LoggerMessage(
        EventId = 1401,
        EventName = "AccountMagicLinkConsumed",
        Level = LogLevel.Information,
        Message = "Account magic link traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogMagicLinkConsumed(ILogger logger, string traceId, string route, string outcome, Guid? userId);

    [LoggerMessage(
        EventId = 1402,
        EventName = "AccountSessionIssued",
        Level = LogLevel.Information,
        Message = "Account session traceId={traceId} route={route} outcome={outcome} userId={userId} method={method}")]
    private static partial void LogSessionIssued(ILogger logger, string traceId, string route, string outcome, Guid userId, string method);

    [LoggerMessage(
        EventId = 1403,
        EventName = "AccountSessionReissued",
        Level = LogLevel.Information,
        Message = "Account session traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogSessionReissued(ILogger logger, string traceId, string route, string outcome, Guid userId);

    [LoggerMessage(
        EventId = 1404,
        EventName = "AccountSessionEnded",
        Level = LogLevel.Information,
        Message = "Account session traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogSessionEnded(ILogger logger, string traceId, string route, string outcome, Guid? userId);

    [LoggerMessage(
        EventId = 1405,
        EventName = "IdentityRateLimited",
        Level = LogLevel.Warning,
        Message = "Identity rate limit traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogIdentityRateLimited(ILogger logger, string traceId, string route, string outcome);

    [LoggerMessage(
        EventId = 1406,
        EventName = "AccountMailUndelivered",
        Level = LogLevel.Warning,
        Message = "Account mail traceId={traceId} route={route} outcome={outcome}: no mail adapter is configured outside Development")]
    private static partial void LogAccountMailUndelivered(ILogger logger, string traceId, string route, string outcome);

    [LoggerMessage(
        EventId = 1407,
        EventName = "AccountSessionsPruned",
        Message = "Account pruning traceId={traceId} route={route} outcome={outcome} sessions={sessions} oneTimeTokens={oneTimeTokens}")]
    private static partial void LogSessionsPruned(ILogger logger, LogLevel level, string traceId, string route, string outcome, int sessions, int oneTimeTokens);

    [LoggerMessage(
        EventId = 1408,
        EventName = "AccountPasswordSignIn",
        Level = LogLevel.Information,
        Message = "Account password sign-in traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogPasswordSignIn(ILogger logger, string traceId, string route, string outcome, Guid? userId);

    [LoggerMessage(
        EventId = 1409,
        EventName = "AccountPasswordReplaced",
        Level = LogLevel.Information,
        Message = "Account password traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogPasswordReplaced(ILogger logger, string traceId, string route, string outcome, Guid userId);

    [LoggerMessage(
        EventId = 1410,
        EventName = "AccountEmailChange",
        Level = LogLevel.Information,
        Message = "Account email change traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogEmailChange(ILogger logger, string traceId, string route, string outcome, Guid userId);

    [LoggerMessage(
        EventId = 1411,
        EventName = "AccountLocaleChanged",
        Level = LogLevel.Information,
        Message = "Account locale traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogLocaleChanged(ILogger logger, string traceId, string route, string outcome, Guid userId);

    /// <summary>
    /// The <c>promote-admin</c> outcome (<c>promoted</c>, <c>already_administrator</c>,
    /// or <c>user_not_found</c>) and the internal user ID; never the email.
    /// </summary>
    public static void AdministratorPromoted(ILogger logger, string outcome, Guid? userId)
    {
        var safeOutcome = SafeToken(outcome, "unknown");
        var level = userId is null ? LogLevel.Warning : LogLevel.Information;
        LogAdministratorPromoted(logger, level, LifecycleTraceId, "promote_admin", safeOutcome, userId);
    }

    /// <summary>
    /// An access update's outcome (<c>updated</c>, <c>unchanged</c>, <c>user_not_found</c>,
    /// <c>final_administrator</c>, or <c>unknown_product_tier</c>) and the internal user ID.
    /// </summary>
    public static void AccountAccessUpdated(ILogger logger, string outcome, Guid userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        LogAccountAccessUpdated(logger, LifecycleTraceId, "account_access", safeOutcome, userId);
    }

    [LoggerMessage(
        EventId = 1412,
        EventName = "AccountAdministratorPromoted",
        Message = "Account administrator promotion traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogAdministratorPromoted(
        ILogger logger,
        LogLevel level,
        string traceId,
        string route,
        string outcome,
        Guid? userId);

    [LoggerMessage(
        EventId = 1413,
        EventName = "AccountAccessUpdated",
        Level = LogLevel.Information,
        Message = "Account access traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogAccountAccessUpdated(ILogger logger, string traceId, string route, string outcome, Guid userId);

    /// <summary>
    /// An external sign-in or link start: the provider slug, the intent (<c>login</c> or
    /// <c>link</c>), the outcome (<c>redirected</c>, <c>unknown_provider</c>,
    /// <c>antiforgery</c>, <c>unauthenticated</c>, <c>reauthentication_required</c>, or
    /// <c>provider_unreachable</c>), and the session user, if any.
    /// </summary>
    public static void ExternalStart(ILogger logger, string slug, string intent, string outcome, Guid? userId)
    {
        var safeOutcome = SafeToken(outcome, "unknown");
        var safeSlug = SafeSlug(slug);
        var safeIntent = SafeToken(intent, "unknown");
        LogExternalStart(logger, LifecycleTraceId, "auth_external_start", safeOutcome, safeSlug, safeIntent, userId);
    }

    /// <summary>
    /// An upstream callback that failed validation or that the provider refused, never its
    /// exception. The outcome is a fixed reason: <c>failed</c>, <c>issuer_mismatch</c> (a
    /// discovery issuer that is not the configured authority), <c>response_invalid</c> (not
    /// a query-mode GET with a code or an error and no token), <c>state_replayed</c>,
    /// <c>state_expired</c>, <c>state_store_full</c>, <c>state_unconsumed</c>,
    /// <c>claims_too_large</c>, <c>ticket_invalid</c>, or <c>ticket_store_full</c>.
    /// </summary>
    public static void ExternalCallbackFailed(ILogger logger, string slug, string outcome = "failed")
    {
        var safeOutcome = SafeToken(outcome, "failed");
        var safeSlug = SafeSlug(slug);
        LogExternalCallbackFailed(logger, LifecycleTraceId, "auth_external_callback", safeOutcome, safeSlug);
    }

    /// <summary>
    /// A completed external ceremony: <c>signed_in</c>, <c>provisioned</c>,
    /// <c>approval_sent</c>, <c>linked</c>, <c>already_linked</c>, or a refusal such as
    /// <c>email_unverified</c>, <c>owned_elsewhere</c>, or <c>session_changed</c>.
    /// </summary>
    public static void ExternalCompleted(ILogger logger, string slug, string outcome, Guid? userId)
    {
        var safeOutcome = SafeToken(outcome, "unknown");
        var safeSlug = SafeSlug(slug);
        LogExternalCompleted(logger, LifecycleTraceId, "auth_external_complete", safeOutcome, safeSlug, userId);
    }

    /// <summary>An external-approval preview or consumption outcome and the account's internal user ID.</summary>
    public static void ExternalApproval(ILogger logger, string outcome, Guid? userId)
    {
        var safeOutcome = SafeToken(outcome, "unknown");
        LogExternalApproval(logger, LifecycleTraceId, "account_external_approval", safeOutcome, userId);
    }

    /// <summary>An unlink outcome: <c>unlinked</c>, <c>not_found</c>, <c>last_sign_in_method</c>, or <c>session_gone</c>.</summary>
    public static void ExternalUnlinked(ILogger logger, string outcome, Guid userId)
    {
        var safeOutcome = SafeToken(outcome, "unknown");
        LogExternalUnlinked(logger, LifecycleTraceId, "account_external_identity", safeOutcome, userId);
    }

    [LoggerMessage(
        EventId = 1414,
        EventName = "AccountExternalStart",
        Level = LogLevel.Information,
        Message = "Account external start traceId={traceId} route={route} outcome={outcome} provider={provider} intent={intent} userId={userId}")]
    private static partial void LogExternalStart(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string provider,
        string intent,
        Guid? userId);

    [LoggerMessage(
        EventId = 1415,
        EventName = "AccountExternalCallbackFailed",
        Level = LogLevel.Warning,
        Message = "Account external callback traceId={traceId} route={route} outcome={outcome} provider={provider}")]
    private static partial void LogExternalCallbackFailed(ILogger logger, string traceId, string route, string outcome, string provider);

    [LoggerMessage(
        EventId = 1416,
        EventName = "AccountExternalCompleted",
        Level = LogLevel.Information,
        Message = "Account external completion traceId={traceId} route={route} outcome={outcome} provider={provider} userId={userId}")]
    private static partial void LogExternalCompleted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string provider,
        Guid? userId);

    [LoggerMessage(
        EventId = 1417,
        EventName = "AccountExternalApproval",
        Level = LogLevel.Information,
        Message = "Account external approval traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogExternalApproval(ILogger logger, string traceId, string route, string outcome, Guid? userId);

    [LoggerMessage(
        EventId = 1418,
        EventName = "AccountExternalIdentityUnlinked",
        Level = LogLevel.Information,
        Message = "Account external identity traceId={traceId} route={route} outcome={outcome} userId={userId}")]
    private static partial void LogExternalUnlinked(ILogger logger, string traceId, string route, string outcome, Guid userId);

    /// <summary>
    /// The <c>migrate</c> client-manifest reconciliation: how many declared clients were
    /// created, updated, had a confidential secret rotated (which revokes that client's
    /// authorizations and tokens), or were already current. Never a client ID or secret.
    /// </summary>
    public static void ProviderClientsReconciled(ILogger logger, int created, int updated, int rotated, int unchanged)
    {
        var outcome = created + updated + rotated == 0 ? "unchanged" : "reconciled";
        LogProviderClientsReconciled(logger, LifecycleTraceId, "migrate_clients", outcome, created, updated, rotated, unchanged);
    }

    /// <summary>The hourly OpenIddict pruning: tokens and authorizations removed.</summary>
    public static void ProviderEntriesPruned(ILogger logger, long tokens, long authorizations)
    {
        LogProviderEntriesPruned(logger, LogLevel.Information, LifecycleTraceId, "provider_pruning", "completed", tokens, authorizations);
    }

    /// <summary>
    /// An OpenIddict pruning run that failed: a warning with the fixed outcome
    /// <c>failed</c> and zero counts, never the exception or its message.
    /// </summary>
    public static void ProviderEntriesPruneFailed(ILogger logger)
    {
        LogProviderEntriesPruned(logger, LogLevel.Warning, LifecycleTraceId, "provider_pruning", "failed", 0, 0);
    }

    [LoggerMessage(
        EventId = 1419,
        EventName = "ProviderClientsReconciled",
        Level = LogLevel.Information,
        Message = "Provider clients traceId={traceId} route={route} outcome={outcome} created={created} updated={updated} rotated={rotated} unchanged={unchanged}")]
    private static partial void LogProviderClientsReconciled(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        int created,
        int updated,
        int rotated,
        int unchanged);

    [LoggerMessage(
        EventId = 1420,
        EventName = "ProviderEntriesPruned",
        Message = "Provider pruning traceId={traceId} route={route} outcome={outcome} tokens={tokens} authorizations={authorizations}")]
    private static partial void LogProviderEntriesPruned(
        ILogger logger,
        LogLevel level,
        string traceId,
        string route,
        string outcome,
        long tokens,
        long authorizations);

    /// <summary>A configured provider slug: lower-case letters, digits, and hyphens, at most 32 characters.</summary>
    private static string SafeSlug(string slug)
    {
        return slug.Length is > 0 and <= 32 &&
               slug.All(static character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-')
            ? slug
            : "unknown";
    }

    /// <summary><c>magic_link</c>, <c>password</c>, or <c>external:</c> plus a slug token.</summary>
    private static string SafeMethod(string method)
    {
        const string ExternalPrefix = "external:";
        return method.StartsWith(ExternalPrefix, StringComparison.Ordinal)
            ? ExternalPrefix + SafeSlug(method[ExternalPrefix.Length..])
            : SafeToken(method, "unknown");
    }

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
