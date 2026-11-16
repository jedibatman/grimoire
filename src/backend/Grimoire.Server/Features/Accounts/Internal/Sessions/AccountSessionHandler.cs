using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>
/// The Accounts session authentication handler (design Decision 2). It reads the
/// protected cookie, looks up the key's digest with the persisted user, and builds the
/// principal. A tampered, unknown, expired, or deleted session is anonymous. A row at
/// least seven days old is reissued once, by the single request that wins the update;
/// the replacement keeps the row's lineage. While the readiness gate is closed, or for
/// any path outside <c>/app-api/**</c>, it returns no result without reading anything.
/// </summary>
internal sealed class AccountSessionHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    ITargetReadinessGate gate,
    IBrowserSessionStore store,
    BrowserSessionIssuer issuer,
    TimeProvider time)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    private readonly ILogger _events = loggerFactory.CreateLogger(TargetDiagnosticEvents.IdentityCategory);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Defense in depth beside the path policy scheme: even a policy that names this
        // scheme directly cannot let the cookie authenticate outside /app-api/**.
        if (!gate.IsOpen ||
            !Request.Path.StartsWithSegments(AccountSessionDefaults.AppApiPath, StringComparison.OrdinalIgnoreCase))
        {
            return AuthenticateResult.NoResult();
        }

        var key = issuer.ReadKey(Context);
        if (key is null)
        {
            return AuthenticateResult.NoResult();
        }

        var now = time.GetUtcNow();
        var session = await store.FindAsync(BrowserSessionIssuer.Digest(key), now, Context.RequestAborted);
        if (session is null)
        {
            return AuthenticateResult.NoResult();
        }

        if (session.ReissuedAt is null && now - session.CreatedAt >= AccountSessionDefaults.ReissueAge)
        {
            var replacement = issuer.Reissue(session);
            if (await store.TryReissueAsync(session, replacement.Row, now, Context.RequestAborted))
            {
                issuer.WriteCookie(Context, replacement);
                TargetDiagnosticEvents.SessionReissued(_events, session.UserId);
                session = session with
                {
                    SessionId = replacement.Row.Id,
                    CreatedAt = replacement.Row.CreatedAt,
                    ExpiresAt = replacement.Row.ExpiresAt,
                    ReissuedAt = null
                };
            }
        }

        Context.Features.Set(new AccountSessionFeature(session));

        return AuthenticateResult.Success(new AuthenticationTicket(AccountSessionPrincipals.Create(session), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        return AccountsAuthenticationResponses.WriteUnauthenticatedAsync(Context);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        return AccountsAuthenticationResponses.WriteForbiddenAsync(Context);
    }
}

/// <summary>
/// The principal a valid session stands for. The session handler and the external
/// starts build it the same way, so an antiforgery token bound to a session user on
/// <c>/app-api/**</c> validates for that user on a <c>/auth/**</c> form post.
/// </summary>
internal static class AccountSessionPrincipals
{
    public static ClaimsPrincipal Create(SessionPrincipal session)
    {
        ArgumentNullException.ThrowIfNull(session);

        var identity = new ClaimsIdentity(
            [
                new Claim(TargetClaimTypes.Subject, session.UserId.ToString("D")),
                new Claim(TargetClaimTypes.Session, session.SessionId.ToString("D")),
                new Claim(
                    TargetClaimTypes.AuthenticationTime,
                    session.AuthenticatedAt.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                    ClaimValueTypes.Integer64),
                new Claim(TargetClaimTypes.AuthenticationMethod, session.AuthenticationMethod)
            ],
            AccountSessionDefaults.Scheme,
            TargetClaimTypes.Subject,
            roleType: null);

        return new ClaimsPrincipal(identity);
    }
}

/// <summary>
/// The Problem Details answers to a challenge or forbid: <c>/app-api/**</c> gets a
/// <c>401</c> instead of a sign-in redirect. They never throw for an unacceptable
/// <c>Accept</c> header, so a challenge cannot fail into the exception pipeline.
/// </summary>
internal static class AccountsAuthenticationResponses
{
    public static Task WriteUnauthenticatedAsync(HttpContext context)
    {
        return TargetProblemResults
            .Problem(
                StatusCodes.Status401Unauthorized,
                "Authentication is required.",
                ProblemTypes.Unauthenticated,
                ProblemDetailsInstances.TargetApi)
            .ExecuteAsync(context);
    }

    public static Task WriteForbiddenAsync(HttpContext context)
    {
        return TargetProblemResults
            .Problem(
                StatusCodes.Status403Forbidden,
                "The signed-in account cannot use this endpoint.",
                ProblemTypes.Forbidden,
                ProblemDetailsInstances.TargetApi)
            .ExecuteAsync(context);
    }
}

/// <summary>
/// The scheme every path outside <c>/app-api/**</c> (and, until the provider lands,
/// <c>/api/v1/**</c>) forwards to: it never authenticates, and its challenge is the
/// same redacted <c>401</c> Problem Details.
/// </summary>
internal sealed class NoResultAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        return Task.FromResult(AuthenticateResult.NoResult());
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        return AccountsAuthenticationResponses.WriteUnauthenticatedAsync(Context);
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        return AccountsAuthenticationResponses.WriteForbiddenAsync(Context);
    }
}
