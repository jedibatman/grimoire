using System.Text;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.AspNetCore;
using Microsoft.Net.Http.Headers;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;
using static OpenIddict.Server.OpenIddictServerEvents;

namespace Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;

/// <summary>Which fixed copy the local error page shows.</summary>
internal enum AuthorizationErrorKind
{
    /// <summary>A malformed request, an unknown client, or an unregistered redirect URI.</summary>
    InvalidRequest,

    /// <summary>A registered client that may not use this flow or these scopes.</summary>
    UnauthorizedClient,

    /// <summary>The resume path with no usable continuation.</summary>
    ContinuationUnavailable,

    /// <summary>A request too large, or too repetitive, to keep while the browser signs in.</summary>
    RequestNotStored,

    /// <summary>A failure on Grimoire's side.</summary>
    Unavailable
}

/// <summary>
/// The local authorization error page (design Decision 12): server-rendered HTML with
/// status <c>400</c> and fixed copy chosen by error kind. It reflects no request value, redirects nowhere, and is not an SPA route.
/// The framing, referrer, and caching headers come from
/// <see cref="TargetResponseSecurity"/>, which covers every authorization path; this page
/// sets them again so it is safe wherever it is written.
/// </summary>
internal static class AuthorizationErrorPage
{
    public static AuthorizationErrorKind KindOf(string? error)
    {
        return error switch
        {
            Errors.UnauthorizedClient or Errors.InvalidClient or Errors.InvalidScope or Errors.UnsupportedResponseType
                or Errors.AccessDenied => AuthorizationErrorKind.UnauthorizedClient,
            Errors.ServerError or Errors.TemporarilyUnavailable => AuthorizationErrorKind.Unavailable,
            _ => AuthorizationErrorKind.InvalidRequest
        };
    }

    public static AuthorizationErrorKind KindOf(ContinuationRefusal refusal)
    {
        return refusal is ContinuationRefusal.RequestTooLarge or ContinuationRefusal.RepeatedParameter
            ? AuthorizationErrorKind.RequestNotStored
            : AuthorizationErrorKind.ContinuationUnavailable;
    }

    /// <summary>The page as a minimal-API result.</summary>
    public static IResult Result(AuthorizationErrorKind kind) => new PageResult(kind);

    public static async Task WriteAsync(HttpContext context, AuthorizationErrorKind kind)
    {
        ArgumentNullException.ThrowIfNull(context);

        var response = context.Response;
        response.StatusCode = StatusCodes.Status400BadRequest;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.Location = default;
        response.Headers[HeaderNames.CacheControl] = TargetResponseSecurity.NoStore;
        response.Headers[HeaderNames.Pragma] = "no-cache";
        response.Headers[HeaderNames.ContentSecurityPolicy] = TargetResponseSecurity.FrameAncestorsNone;
        response.Headers[HeaderNames.XContentTypeOptions] = TargetResponseSecurity.NoSniff;
        response.Headers["Referrer-Policy"] = TargetResponseSecurity.NoReferrer;

        var body = Encoding.UTF8.GetBytes(Render(kind));
        response.ContentLength = body.Length;
        await response.Body.WriteAsync(body, context.RequestAborted);
    }

    /// <summary>The fixed HTML for <paramref name="kind"/>. Nothing in it comes from the request.</summary>
    internal static string Render(AuthorizationErrorKind kind)
    {
        var (title, explanation) = Copy(kind);
        return $$"""
            <!doctype html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="referrer" content="no-referrer">
            <meta name="robots" content="noindex">
            <title>{{title}} | Grimoire</title>
            <style>
            :root { color: #eeeaf5; background: #18161f; font-family: Inter, ui-sans-serif, system-ui, -apple-system, BlinkMacSystemFont, "Segoe UI", sans-serif; }
            body { min-width: 20rem; margin: 0; }
            main { box-sizing: border-box; max-width: 40rem; margin: 3rem auto; padding: 1.5rem; border: 1px solid #484153; border-radius: 0.75rem; background: #211e2a; }
            .eyebrow { margin: 0 0 0.5rem; color: #bdb5c8; font-size: 0.85rem; font-weight: 700; letter-spacing: 0.08em; text-transform: uppercase; }
            h1 { margin: 0 0 1rem; font-size: 1.6rem; line-height: 1.25; }
            p { line-height: 1.6; }
            a { color: #f4cb7d; }
            a:hover { color: #ffe0a5; }
            a:focus-visible { outline: 0.2rem solid #f7d38f; outline-offset: 0.2rem; }
            @media (max-width: 30rem) { main { margin: 1rem; } }
            </style>
            </head>
            <body>
            <main>
            <p class="eyebrow">Authorization</p>
            <h1>{{title}}</h1>
            <p>{{explanation}}</p>
            <p><a href="/">Go to Grimoire</a></p>
            </main>
            </body>
            </html>
            """;
    }

    private static (string Title, string Explanation) Copy(AuthorizationErrorKind kind)
    {
        return kind switch
        {
            AuthorizationErrorKind.UnauthorizedClient => (
                "This Application Cannot Sign In Here",
                "The application that sent you here is not allowed to make this request. Return to it and try again, or contact whoever runs it."),
            AuthorizationErrorKind.ContinuationUnavailable => (
                "This Sign-In Cannot Continue",
                "The request to continue was not found, has expired, or was already used. Return to the application you came from and start signing in again."),
            AuthorizationErrorKind.RequestNotStored => (
                "This Sign-In Request Cannot Be Kept",
                "The request is too large or repeats a parameter, so Grimoire cannot hold it while you sign in. Return to the application you came from and try again."),
            AuthorizationErrorKind.Unavailable => (
                "Sign-In Is Unavailable",
                "Grimoire could not finish this request. Wait a moment, then return to the application you came from and try again."),
            _ => (
                "This Sign-In Request Is Not Valid",
                "Grimoire does not recognize the application or the address it asked to return to, or the request is malformed. Grimoire did not send you anywhere. Return to the application you came from and try again.")
        };
    }

    private sealed class PageResult(AuthorizationErrorKind kind) : IResult, IStatusCodeHttpResult, IContentTypeHttpResult
    {
        public int? StatusCode => StatusCodes.Status400BadRequest;

        public string ContentType => "text/html; charset=utf-8";

        public Task ExecuteAsync(HttpContext httpContext) => WriteAsync(httpContext, kind);
    }
}

/// <summary>
/// Shows the local error page for an authorization error OpenIddict will not redirect:
/// one found before the client and redirect URI were validated, such as an unknown
/// client, an unregistered redirect URI, or a non-GET request. OpenIddict would
/// otherwise write a plain-text body. An error with a validated redirect URI, such as
/// <c>login_required</c>, still goes back to the client with its <c>state</c>.
/// </summary>
internal sealed class AuthorizationLocalErrorHandler : IOpenIddictServerHandler<ApplyAuthorizationResponseContext>
{
    public static OpenIddictServerHandlerDescriptor Descriptor { get; } =
        OpenIddictServerHandlerDescriptor.CreateBuilder<ApplyAuthorizationResponseContext>()
            .UseSingletonHandler<AuthorizationLocalErrorHandler>()
            .SetOrder(OpenIddictServerAspNetCoreHandlers.ProcessLocalErrorResponse<ApplyAuthorizationResponseContext>.Descriptor.Order - 1)
            .SetType(OpenIddictServerHandlerType.Custom)
            .Build();

    public async ValueTask HandleAsync(ApplyAuthorizationResponseContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrEmpty(context.Response.Error) ||
            !string.IsNullOrEmpty(context.RedirectUri) ||
            context.Transaction.GetHttpRequest()?.HttpContext is not { } http)
        {
            return;
        }

        var logger = http.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger(TargetDiagnosticEvents.IdentityCategory);
        TargetDiagnosticEvents.AuthorizationRefused(logger, "openid_authorize", context.Response.Error);

        await AuthorizationErrorPage.WriteAsync(http, AuthorizationErrorPage.KindOf(context.Response.Error));
        context.HandleRequest();
    }
}
