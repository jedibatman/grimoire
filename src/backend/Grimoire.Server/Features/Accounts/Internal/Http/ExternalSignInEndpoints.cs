using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;

namespace Grimoire.Server.Features.Accounts.Internal.Http;

/// <summary>
/// The upstream OpenID Connect browser endpoints under <c>/auth</c> (design Decision 9).
/// They sit outside <c>/app-api</c>, so the path policy scheme gives them no principal
/// and the session cookie authenticates none of them; each reads the browser session
/// itself where it needs one. All are anonymous to the fallback policy and run their own
/// checks.
/// <list type="bullet">
/// <item><c>POST /auth/{slug}</c>: starts sign-in. A form post carrying the antiforgery
/// token (form field <c>__RequestVerificationToken</c>), with an optional
/// <c>returnUrl</c>.</item>
/// <item><c>POST /auth/{slug}/link</c>: starts linking for the signed-in user. It also
/// needs a session whose authentication is at most ten minutes old; its return path is
/// always <c>/users/settings</c>.</item>
/// <item><c>GET /auth/{slug}/callback</c>: the handler's callback, served inside
/// authentication, never by an endpoint.</item>
/// <item><c>GET /auth/{slug}/complete</c>: takes the five-minute single-use external cookie
/// once and reconciles the identity.</item>
/// </list>
/// The starts and the completion are top-level browser navigations, which cannot show a
/// Problem Details body. A start that passes its checks answers <c>302</c> to the
/// provider. Every refusal (antiforgery, an unknown provider, an oversized form, the rate
/// limit, a closed readiness gate, no session or a stale one for a link, an unreachable
/// provider) answers <c>303</c> to a fixed local page with a <c>reason</c>, creates no
/// ceremony state, and never contacts the provider. There is no GET start: any other
/// method or path under <c>/auth</c> is the redacted <c>404</c> boundary fallback.
/// </summary>
internal static class ExternalSignInEndpoints
{
    public const string RoutePrefix = "/auth";
    public const string StartRateLimit = "identity-external-starts";
    public const string ReturnUrlField = "returnUrl";

    /// <summary>
    /// The action query a sign-in start carries while the sign-in page continues an
    /// authorization (<c>?continue=authorize</c>). It only keeps that mode on a refused start's
    /// page; it never changes where a successful sign-in returns.
    /// </summary>
    public const string ContinueQuery = "continue";

    /// <summary>The one value of <see cref="ContinueQuery"/> that keeps the mode.</summary>
    public const string ContinueAuthorizeValue = "authorize";

    /// <summary>The largest accepted start form: 16 KiB, as for account JSON bodies.</summary>
    public const int MaxFormBytes = AccountEndpoints.MaxBodyBytes;

    private static readonly ExternalStartRefusals SignInRefusals = new(
        Failed: ExternalRedirects.SignInFailed,
        RateLimited: ExternalRedirects.SignInRateLimited,
        Unavailable: ExternalRedirects.ProviderUnavailable,
        SignInRequired: ExternalRedirects.SignInFailed,
        ReauthenticationRequired: ExternalRedirects.SignInFailed)
    {
        KeepsContinueAuthorization = true
    };

    private static readonly ExternalStartRefusals LinkRefusals = new(
        Failed: ExternalRedirects.LinkFailed,
        RateLimited: ExternalRedirects.LinkRateLimited,
        Unavailable: ExternalRedirects.LinkFailed,
        SignInRequired: ExternalRedirects.LinkSignInRequired,
        ReauthenticationRequired: ExternalRedirects.LinkReauthenticationRequired);

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(RoutePrefix)
            .WithTags(TargetOpenApi.ExternalSignInTag)
            .RequireIdentityGate()
            .AllowAnonymous();

        group
            .MapPost("/{slug}", StartSignInAsync)
            .WithName("StartExternalSignIn")
            .WithSummary("Start signing in with an external provider (a browser form post)")
            .WithDescription(
                "A top-level form post, never a fetch. Fetch the token from GET /app-api/account/antiforgery " +
                "and send it in the form field it names (__RequestVerificationToken). On success the browser " +
                "is redirected to the provider, and the ceremony ends at GET /auth/{slug}/complete. A refused " +
                "start redirects with 303 to a fixed page and never reaches the provider. The sign-in page " +
                "posts to /auth/{slug}?continue=authorize while it continues an authorization; that query " +
                "only keeps the mode on a refused start's page.")
            .WithStart(SignInRefusals)
            .Accepts<ExternalSignInStartForm>("application/x-www-form-urlencoded")
            .WithRedirectLocations(
                StatusCodes.Status303SeeOther,
                "A refused start: an antiforgery failure, an unknown provider, or an oversized form " +
                "(external-failed); the rate limit (external-rate-limited); a closed identity gate or an " +
                "unreachable provider (external-unavailable). Each adds continue=authorize when the action " +
                "query is exactly continue=authorize; an antiforgery failure, an unknown provider, or an " +
                "unreachable provider also adds it when the form's returnUrl is /openid/authorize/continue.",
                ExternalRedirects.SignInFailed,
                ExternalRedirects.SignInRateLimited,
                ExternalRedirects.ProviderUnavailable,
                ExternalRedirects.SignInFailed + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.SignInRateLimited + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.ProviderUnavailable + ExternalRedirects.ContinueAuthorization);

        group
            .MapPost("/{slug}/link", StartLinkAsync)
            .WithName("StartExternalLink")
            .WithSummary("Start linking an external provider to the signed-in account (a browser form post)")
            .WithDescription(
                "A top-level form post from account settings, never a fetch. It needs a session whose sign-in " +
                "is at most ten minutes old and the antiforgery token fetched for that session. The ceremony " +
                "ends at GET /auth/{slug}/complete, which returns to /users/settings. A refused start " +
                "redirects with 303 to a fixed page and never reaches the provider.")
            .WithStart(LinkRefusals)
            .Accepts<ExternalLinkStartForm>("application/x-www-form-urlencoded")
            .WithRedirectLocations(
                StatusCodes.Status303SeeOther,
                "A refused start: an antiforgery failure, an unknown provider, an oversized form, a closed " +
                "identity gate, or an unreachable provider (external-link-failed); the rate limit " +
                "(external-rate-limited); no session (sign-in-required); a session older than ten minutes " +
                "(reauthentication-required).",
                ExternalRedirects.LinkFailed,
                ExternalRedirects.LinkRateLimited,
                ExternalRedirects.LinkSignInRequired,
                ExternalRedirects.LinkReauthenticationRequired);

        group
            .MapGet("/{slug}/complete", CompleteAsync)
            .WithName("CompleteExternalSignIn")
            .WithSummary("Finish an external sign-in or link (a browser redirect)")
            .WithDescription(
                "Reached only by the redirect from the provider callback. Takes the single-use external cookie " +
                "and redirects: after a sign-in to the validated return path from the start; otherwise to a " +
                "fixed page. While the identity gate is closed it redirects with 303 to the unavailable page.")
            .WithMetadata(new TargetIdentityGateRedirectMetadata(ExternalRedirects.ProviderUnavailable))
            .Produces(StatusCodes.Status302Found)
            .Produces(StatusCodes.Status303SeeOther)
            .WithRedirectLocations(
                StatusCodes.Status302Found,
                "The validated return path after a sign-in, or a fixed page. A refused sign-in whose start " +
                "returned to /openid/authorize/continue adds continue=authorize.",
                "{returnUrl}",
                ExternalRedirects.SignInFailed,
                ExternalRedirects.ApprovalSent,
                ExternalRedirects.EmailMissing,
                ExternalRedirects.EmailUnverified,
                ExternalRedirects.SignInFailed + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.ApprovalSent + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.EmailMissing + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.EmailUnverified + ExternalRedirects.ContinueAuthorization,
                ExternalRedirects.Linked,
                ExternalRedirects.AlreadyLinked,
                ExternalRedirects.IdentityTaken,
                ExternalRedirects.LinkFailed)
            .WithRedirectLocations(
                StatusCodes.Status303SeeOther,
                "The identity gate is closed.",
                ExternalRedirects.ProviderUnavailable);
    }

    /// <summary>The shared shape of both starts: the rate limit, the size limit, the gate redirect, and the 302.</summary>
    private static RouteHandlerBuilder WithStart(this RouteHandlerBuilder builder, ExternalStartRefusals refusals)
    {
        return builder
            .RequireRateLimiting(StartRateLimit)
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaxFormBytes))
            .WithMetadata(refusals)
            .WithMetadata(new TargetIdentityGateRedirectMetadata(refusals.Unavailable)
            {
                Select = request => refusals.For(request, refusals.Unavailable)
            })
            .Produces(StatusCodes.Status302Found)
            .Produces(StatusCodes.Status303SeeOther)
            .WithRedirectLocations(StatusCodes.Status302Found, "The provider's authorization endpoint.");
    }

    private static Task<IResult> StartSignInAsync(
        string slug,
        HttpContext context,
        ExternalProviderCatalog providers,
        ExternalRequestSession sessions,
        ILoggerFactory loggers)
    {
        return StartAsync(context, slug, ExternalIntents.SignIn, SignInRefusals, providers, sessions, loggers);
    }

    private static Task<IResult> StartLinkAsync(
        string slug,
        HttpContext context,
        ExternalProviderCatalog providers,
        ExternalRequestSession sessions,
        ILoggerFactory loggers)
    {
        return StartAsync(context, slug, ExternalIntents.Link, LinkRefusals, providers, sessions, loggers);
    }

    private static async Task<IResult> StartAsync(
        HttpContext context,
        string slug,
        string intent,
        ExternalStartRefusals refusals,
        ExternalProviderCatalog providers,
        ExternalRequestSession sessions,
        ILoggerFactory loggers)
    {
        var events = loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory);
        if (!providers.IsConfigured(slug))
        {
            TargetDiagnosticEvents.ExternalStart(events, "unknown", intent, "unknown_provider", null);
            return new SeeOtherResult(await RefusalLocationAsync(context, refusals, refusals.Failed));
        }

        if (context.Request.ContentLength > MaxFormBytes)
        {
            TargetDiagnosticEvents.ExternalStart(events, slug, intent, "payload_too_large", null);
            return new SeeOtherResult(refusals.Failed);
        }

        var session = await sessions.ReadAsync(context, context.RequestAborted);
        if (!await ExternalRequestSession.ValidateAntiforgeryAsync(context, session))
        {
            TargetDiagnosticEvents.ExternalStart(events, slug, intent, "antiforgery", session?.UserId);
            return new SeeOtherResult(await RefusalLocationAsync(context, refusals, refusals.Failed));
        }

        var properties = new AuthenticationProperties { RedirectUri = ExternalAuthentication.CompletePath(slug) };
        properties.Items[ExternalItems.Slug] = slug;
        properties.Items[ExternalItems.Intent] = intent;
        context.RequestServices.GetRequiredService<ExternalStateLedger>().Stamp(properties);
        if (intent == ExternalIntents.Link)
        {
            if (session is null)
            {
                TargetDiagnosticEvents.ExternalStart(events, slug, intent, "unauthenticated", null);
                return new SeeOtherResult(refusals.SignInRequired);
            }

            var now = context.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
            if (now - session.AuthenticatedAt > AccountSessionDefaults.RecentAuthentication)
            {
                TargetDiagnosticEvents.ExternalStart(events, slug, intent, "reauthentication_required", session.UserId);
                return new SeeOtherResult(refusals.ReauthenticationRequired);
            }

            properties.Items[ExternalItems.LinkingUser] = session.UserId.ToString("D");
            properties.Items[ExternalItems.ReturnPath] = ExternalRedirects.SettingsPath;
        }
        else
        {
            // The antiforgery check has already read and buffered the form.
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            properties.Items[ExternalItems.ReturnPath] = TargetReturnPaths.Sanitize(form[ReturnUrlField].ToString());
        }

        try
        {
            await context.ChallengeAsync(ExternalAuthentication.SchemeFor(slug), properties);
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException or IOException or TaskCanceledException)
        {
            // The provider's discovery document could not be read: no redirect, no state.
            TargetDiagnosticEvents.ExternalStart(events, slug, intent, "provider_unreachable", session?.UserId);
            return new SeeOtherResult(await RefusalLocationAsync(context, refusals, refusals.Unavailable));
        }

        TargetDiagnosticEvents.ExternalStart(events, slug, intent, "redirected", session?.UserId);
        return Results.Empty;
    }

    /// <summary>
    /// Where a refused start goes: the fixed page, which for a sign-in start keeps Continue
    /// Authorization mode when its action query asks for it (<see cref="ExternalStartRefusals.For"/>)
    /// or its form <c>returnUrl</c> is the authorization resume path
    /// (<see cref="ExternalRedirects.ForSignIn"/>). A link start, an oversized body, or a form that
    /// cannot be read gets the fixed page unchanged. The form is capped at
    /// <see cref="MaxFormBytes"/> by the endpoint's size limit, and the antiforgery check may
    /// already have buffered it.
    /// </summary>
    internal static async Task<string> RefusalLocationAsync(
        HttpContext context,
        ExternalStartRefusals refusals,
        string location)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(refusals);

        var fromQuery = refusals.For(context.Request, location);
        if (!string.Equals(fromQuery, location, StringComparison.Ordinal))
        {
            return fromQuery;
        }

        if (!refusals.KeepsContinueAuthorization ||
            context.Request.ContentLength > MaxFormBytes ||
            !context.Request.HasFormContentType)
        {
            return location;
        }

        try
        {
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            return ExternalRedirects.ForSignIn(location, TargetReturnPaths.Sanitize(form[ReturnUrlField].ToString()));
        }
        catch (Exception exception) when (exception is InvalidDataException or BadHttpRequestException or IOException or OperationCanceledException)
        {
            return location;
        }
    }

    private static async Task<IResult> CompleteAsync(
        string slug,
        HttpContext context,
        ExternalTicketCookie tickets,
        ExternalProviderCatalog providers,
        ExternalRequestSession sessions,
        ExternalIdentityService identities,
        ILoggerFactory loggers)
    {
        var completion = tickets.Take(context, slug);
        if (completion is null)
        {
            // The route value is the browser's; only a configured slug is recorded.
            TargetDiagnosticEvents.ExternalCompleted(
                loggers.CreateLogger(TargetDiagnosticEvents.IdentityCategory),
                providers.IsConfigured(slug) ? slug : "unknown",
                "ticket_missing",
                null);
            return TypedResults.Redirect(ExternalRedirects.SignInFailed);
        }

        var session = await sessions.ReadAsync(context, context.RequestAborted);
        var result = await identities.CompleteAsync(context, completion, session, context.RequestAborted);
        return TypedResults.Redirect(result.Location);
    }
}

/// <summary>
/// The browser session of a <c>/auth</c> request, read directly from the cookie and the
/// session store: no authentication scheme runs there, and nothing is reissued.
/// </summary>
internal sealed class ExternalRequestSession(
    BrowserSessionIssuer issuer,
    IBrowserSessionStore store,
    TimeProvider time)
{
    public async Task<SessionPrincipal?> ReadAsync(HttpContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var key = issuer.ReadKey(context);
        return key is null
            ? null
            : await store.FindAsync(BrowserSessionIssuer.Digest(key), time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// Validates the antiforgery form field (or header) against the browser's session
    /// user, as <c>/app-api</c> does: a token fetched while anonymous fails once a
    /// session exists, and one bound to a user fails for any other. The request's own
    /// principal is restored afterwards, so nothing downstream sees a session principal.
    /// </summary>
    public static async Task<bool> ValidateAntiforgeryAsync(HttpContext context, SessionPrincipal? session)
    {
        ArgumentNullException.ThrowIfNull(context);

        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        var original = context.User;
        if (session is not null)
        {
            context.User = AccountSessionPrincipals.Create(session);
        }

        try
        {
            await antiforgery.ValidateRequestAsync(context);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
        catch (BadHttpRequestException)
        {
            return false;
        }
        finally
        {
            context.User = original;
        }
    }
}

/// <summary>
/// Where a refused start sends the browser, by refusal. The endpoint uses it, and so does
/// the rate limiter's rejection, which runs before the endpoint.
/// </summary>
internal sealed record ExternalStartRefusals(
    string Failed,
    string RateLimited,
    string Unavailable,
    string SignInRequired,
    string ReauthenticationRequired)
{
    /// <summary>True for sign-in starts, whose refusals may keep Continue Authorization mode.</summary>
    public bool KeepsContinueAuthorization { get; init; }

    /// <summary>
    /// <paramref name="location"/>, with <c>continue=authorize</c> added for a sign-in start whose
    /// action query has exactly one <c>continue</c> value, <c>authorize</c>. Reads only the query,
    /// so the rate limiter and the closed gate can use it before the endpoint runs.
    /// </summary>
    public string For(HttpRequest request, string location)
    {
        ArgumentNullException.ThrowIfNull(request);

        return KeepsContinueAuthorization &&
               request.Query.TryGetValue(ExternalSignInEndpoints.ContinueQuery, out var values) &&
               values.Count == 1 &&
               string.Equals(values[0], ExternalSignInEndpoints.ContinueAuthorizeValue, StringComparison.Ordinal)
            ? ExternalRedirects.ContinuingAuthorization(location)
            : location;
    }
}

/// <summary>A <c>303 See Other</c> to a fixed local page, with no body.</summary>
internal sealed class SeeOtherResult(string location) : IResult, IStatusCodeHttpResult
{
    public int? StatusCode => StatusCodes.Status303SeeOther;

    public string Location => location;

    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
        httpContext.Response.Headers.Location = location;
        return Task.CompletedTask;
    }
}
