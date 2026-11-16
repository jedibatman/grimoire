namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The pass-through authorization events (Task 6.2, design Decisions 12 and 17): event IDs
/// <c>1430</c>–<c>1434</c>. Each records only a fixed outcome code, a validated client ID,
/// and the internal user ID; never a request parameter, redirect URI, state, code, or cookie.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    /// <summary>A signed-in browser was granted an authorization code for a validated client.</summary>
    public static void AuthorizationGranted(ILogger logger, string clientId, Guid userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeClientId = SafeClientId(clientId);
        LogAuthorizationGranted(logger, LifecycleTraceId, "openid_authorize", "granted", safeClientId, userId);
    }

    /// <summary>
    /// A continuation was stored and the browser sent to sign-in. The outcome is
    /// <c>sign_in_required</c>, <c>prompt_login</c>, or <c>max_age_expired</c>; the last two
    /// also signed the presented session out, whose user is recorded.
    /// </summary>
    public static void AuthorizationContinuationStored(ILogger logger, string outcome, string clientId, Guid? userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeToken(outcome, "unknown");
        var safeClientId = SafeClientId(clientId);
        LogAuthorizationContinuationStored(logger, LifecycleTraceId, "openid_authorize", safeOutcome, safeClientId, userId);
    }

    /// <summary>An anonymous <c>prompt=none</c> request, or one whose session is too old, got <c>login_required</c>.</summary>
    public static void AuthorizationLoginRequired(ILogger logger, string clientId, Guid? userId)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeClientId = SafeClientId(clientId);
        LogAuthorizationLoginRequired(logger, LifecycleTraceId, "openid_authorize", "login_required", safeClientId, userId);
    }

    /// <summary>A stored continuation was used: the browser was sent back to the authorization endpoint.</summary>
    public static void AuthorizationResumed(ILogger logger)
    {
        LogAuthorizationResumed(logger, LifecycleTraceId, "openid_authorize_continue", "resumed");
    }

    /// <summary>
    /// The local error page was shown. The outcome is a fixed refusal
    /// (<c>request_too_large</c>, <c>repeated_parameter</c>, <c>continuation_missing</c>,
    /// <c>continuation_invalid</c>, or <c>continuation_expired</c>) or the OAuth error code
    /// OpenIddict chose for a request it would not redirect, such as <c>invalid_request</c>
    /// for an unknown client or an unregistered redirect URI.
    /// </summary>
    public static void AuthorizationRefused(ILogger logger, string route, string outcome)
    {
        var safeRoute = SafeToken(route, "openid_authorize");
        var safeOutcome = SafeToken(outcome, "unknown");
        LogAuthorizationRefused(logger, LifecycleTraceId, safeRoute, safeOutcome);
    }

    [LoggerMessage(
        EventId = 1430,
        EventName = "AuthorizationGranted",
        Level = LogLevel.Information,
        Message = "Authorization traceId={traceId} route={route} outcome={outcome} clientId={clientId} userId={userId}")]
    private static partial void LogAuthorizationGranted(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string clientId,
        Guid userId);

    [LoggerMessage(
        EventId = 1431,
        EventName = "AuthorizationContinuationStored",
        Level = LogLevel.Information,
        Message = "Authorization continuation traceId={traceId} route={route} outcome={outcome} clientId={clientId} userId={userId}")]
    private static partial void LogAuthorizationContinuationStored(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string clientId,
        Guid? userId);

    [LoggerMessage(
        EventId = 1432,
        EventName = "AuthorizationLoginRequired",
        Level = LogLevel.Information,
        Message = "Authorization traceId={traceId} route={route} outcome={outcome} clientId={clientId} userId={userId}")]
    private static partial void LogAuthorizationLoginRequired(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        string clientId,
        Guid? userId);

    [LoggerMessage(
        EventId = 1433,
        EventName = "AuthorizationResumed",
        Level = LogLevel.Information,
        Message = "Authorization continuation traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogAuthorizationResumed(ILogger logger, string traceId, string route, string outcome);

    [LoggerMessage(
        EventId = 1434,
        EventName = "AuthorizationRefused",
        Level = LogLevel.Warning,
        Message = "Authorization refused traceId={traceId} route={route} outcome={outcome}")]
    private static partial void LogAuthorizationRefused(ILogger logger, string traceId, string route, string outcome);

    /// <summary>
    /// A client ID OpenIddict already validated against a registered client: printable
    /// ASCII without spaces or quotes, at most 100 characters (the store's column width).
    /// </summary>
    private static string SafeClientId(string clientId)
    {
        return clientId.Length is > 0 and <= 100 &&
               clientId.All(static character =>
                   character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_' or '.' or ':')
            ? clientId
            : "invalid";
    }
}
