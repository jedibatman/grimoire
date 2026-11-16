using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Http;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;

/// <summary>
/// The pass-through authorization endpoints and the continuation resume path (Task 6.2,
/// design Decision 12). OpenIddict has already validated the client, redirect URI,
/// response type, PKCE, scopes, and prompt values before either authorization path runs;
/// an unknown client or unregistered redirect URI never reaches it and gets the local
/// error page from <see cref="AuthorizationLocalErrorHandler"/>.
/// <list type="bullet">
/// <item>A signed-in browser gets a code at once: consent is implicit for manifest
/// clients, <c>sub</c> and <c>auth_time</c> come from the session, and
/// <c>catalog:admin</c> is kept only for an internal administrator. OpenIddict creates an
/// ad hoc authorization for each flow.</item>
/// <item>An anonymous browser gets <c>login_required</c> for <c>prompt=none</c>;
/// otherwise its request is stored in the continuation cookie and it goes to
/// <c>/users/log-in?continue=authorize</c>.</item>
/// <item><c>prompt=login</c>, or a <c>max_age</c> older than the session's authentication
/// time, signs the browser out, stores the request, and goes to sign-in.</item>
/// </list>
/// The browser session is read directly from the cookie and the session store, as the
/// external starts do: the session scheme authenticates only <c>/app-api</c>.
/// </summary>
internal static class AuthorizationEndpoints
{
    /// <summary>Where an anonymous authorization request sends the browser.</summary>
    public const string SignInLocation = "/users/log-in?continue=authorize";

    /// <summary>Services the authorization endpoints need. Called from <c>ProviderServices.AddProvider</c>.</summary>
    public static void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<AuthorizationContinuationCookie>();
        services.AddOpenIddict().AddServer(static options =>
            options.AddEventHandler(AuthorizationLocalErrorHandler.Descriptor));
    }

    /// <summary>
    /// Maps <c>/openid/authorize</c>, <c>/oauth/authorize</c>, and
    /// <c>/openid/authorize/continue</c>. Called from <c>ProviderEndpoints.Map</c>, which
    /// runs before the boundary fallbacks and the SPA fallback.
    /// </summary>
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        foreach (var path in new[] { ProviderDefaults.AuthorizationPath, ProviderDefaults.AuthorizationAliasPath })
        {
            endpoints.MapGet(path, AuthorizeAsync)
                .AllowAnonymous()
                .ExcludeFromDescription();
        }

        endpoints.MapGet(ProviderDefaults.AuthorizationContinuePath, Continue)
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> AuthorizeAsync(
        HttpContext http,
        ExternalRequestSession sessions,
        IDbContextFactory<AccountsDbContext> contexts,
        IOpenIddictApplicationManager applications,
        AuthorizationContinuationCookie continuation,
        SessionEndService sessionEnd,
        TimeProvider time,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var request = http.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The authorization endpoint was reached without an OpenIddict request.");
        var clientId = request.ClientId
            ?? throw new InvalidOperationException("OpenIddict accepted an authorization request without a client.");
        var events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);
        if (!TryReadMaxAge(request, out var maxAge))
        {
            // The client and redirect URI are validated by now, so this is an OAuth error redirect.
            TargetDiagnosticEvents.AuthorizationRefused(events, "openid_authorize", "invalid_max_age");
            return OAuthError(Errors.InvalidRequest, "The max_age parameter must be a non-negative integer.");
        }

        var session = await sessions.ReadAsync(http, cancellationToken);
        ProviderSubject? subject = null;
        if (session is not null)
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            subject = await ProviderPrincipals.FindSubjectAsync(db, session.UserId, cancellationToken);
        }

        var promptNone = request.HasPromptValue(PromptValues.None);
        if (session is null || subject is null)
        {
            if (promptNone)
            {
                TargetDiagnosticEvents.AuthorizationLoginRequired(events, clientId, userId: null);
                return LoginRequired("The user is not signed in.");
            }

            return StoreAndSignIn(http, request, continuation, events, "sign_in_required", clientId, userId: null);
        }

        // max_age=0 always asks for a fresh sign-in, as prompt=login does.
        var maxAgeExpired = maxAge is { } seconds &&
            (seconds == 0 || time.GetUtcNow() - session.AuthenticatedAt > TimeSpan.FromSeconds(seconds));
        if (promptNone && maxAgeExpired)
        {
            TargetDiagnosticEvents.AuthorizationLoginRequired(events, clientId, session.UserId);
            return LoginRequired("The user must sign in again.");
        }

        if (request.HasPromptValue(PromptValues.Login) || maxAgeExpired)
        {
            // Store first: a request that cannot be kept leaves the browser signed in.
            var refusal = continuation.TryCreate(http.Request, request, out var stored);
            if (refusal != ContinuationRefusal.None)
            {
                return Refuse(events, refusal);
            }

            await sessionEnd.EndAsync(http, cancellationToken);
            continuation.Write(http, stored!);
            TargetDiagnosticEvents.AuthorizationContinuationStored(
                events,
                maxAgeExpired ? "max_age_expired" : "prompt_login",
                clientId,
                session.UserId);
            return Results.Redirect(SignInLocation);
        }

        var mayRefresh = await ProviderPrincipals.ClientMayRefreshAsync(applications, clientId, cancellationToken);
        var principal = ProviderPrincipals.Create(
            subject,
            ProviderPrincipals.FilterScopes(request.GetScopes(), subject.IsAdministrator),
            session.AuthenticatedAt,
            mayRefresh);
        TargetDiagnosticEvents.AuthorizationGranted(events, clientId, subject.UserId);
        return Results.SignIn(principal, authenticationScheme: ProviderDefaults.ServerScheme);
    }

    /// <summary>
    /// Clears the continuation cookie and sends the browser back to the stored request on
    /// its original path with <c>303</c>, so OpenIddict validates it again from the start.
    /// Nothing here issues a code.
    /// </summary>
    private static IResult Continue(
        HttpContext http,
        AuthorizationContinuationCookie continuation,
        ILoggerFactory loggers)
    {
        var events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);
        var refusal = continuation.TryTake(http, out var stored);
        if (refusal != ContinuationRefusal.None)
        {
            TargetDiagnosticEvents.AuthorizationRefused(events, "openid_authorize_continue", ContinuationRefusals.Code(refusal));
            return AuthorizationErrorPage.Result(AuthorizationErrorPage.KindOf(refusal));
        }

        TargetDiagnosticEvents.AuthorizationResumed(events);
        return new SeeOtherResult(stored!.Location);
    }

    private static IResult StoreAndSignIn(
        HttpContext http,
        OpenIddictRequest request,
        AuthorizationContinuationCookie continuation,
        ILogger events,
        string outcome,
        string clientId,
        Guid? userId)
    {
        var refusal = continuation.TryCreate(http.Request, request, out var stored);
        if (refusal != ContinuationRefusal.None)
        {
            return Refuse(events, refusal);
        }

        continuation.Write(http, stored!);
        TargetDiagnosticEvents.AuthorizationContinuationStored(events, outcome, clientId, userId);
        return Results.Redirect(SignInLocation);
    }

    private static IResult Refuse(ILogger events, ContinuationRefusal refusal)
    {
        TargetDiagnosticEvents.AuthorizationRefused(events, "openid_authorize", ContinuationRefusals.Code(refusal));
        return AuthorizationErrorPage.Result(AuthorizationErrorPage.KindOf(refusal));
    }

    /// <summary>The largest <c>max_age</c> honored, in seconds; any larger value is clamped to it.</summary>
    public const long MaxAgeCeilingSeconds = int.MaxValue;

    /// <summary>
    /// Reads <c>max_age</c> from the raw parameter, not OpenIddict's parsed value, which drops a
    /// non-integer silently. Absent is <see langword="null"/>. Present, it must be ASCII decimal
    /// characters only (a non-negative integer); a value above <see cref="MaxAgeCeilingSeconds"/>
    /// is clamped, so no time arithmetic can overflow. Anything else, a repeated parameter
    /// included, fails.
    /// </summary>
    internal static bool TryReadMaxAge(OpenIddictRequest request, out long? maxAge)
    {
        ArgumentNullException.ThrowIfNull(request);

        maxAge = null;
        if (request.GetParameter(Parameters.MaxAge) is not { } parameter)
        {
            return true;
        }

        var value = parameter.ToString();
        if (string.IsNullOrEmpty(value) || !value.All(char.IsAsciiDigit))
        {
            return false;
        }

        var significant = value.TrimStart('0');
        maxAge = significant.Length > 10
            ? MaxAgeCeilingSeconds
            : Math.Min(
                significant.Length == 0 ? 0 : long.Parse(significant, System.Globalization.CultureInfo.InvariantCulture),
                MaxAgeCeilingSeconds);
        return true;
    }

    /// <summary><c>login_required</c>, redirected to the validated redirect URI with the original <c>state</c>.</summary>
    private static IResult LoginRequired(string description)
    {
        return OAuthError(Errors.LoginRequired, description);
    }

    /// <summary>An OAuth error, redirected to the validated redirect URI with the original <c>state</c>.</summary>
    private static IResult OAuthError(string error, string description)
    {
        return Results.Forbid(
            new AuthenticationProperties(new Dictionary<string, string?>
            {
                [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
                [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description
            }),
            [ProviderDefaults.ServerScheme]);
    }
}
