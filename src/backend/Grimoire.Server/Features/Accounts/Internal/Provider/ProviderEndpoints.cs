using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// The provider's pass-through endpoints. OpenIddict validates each request inside
/// authentication first; these run only for a request it accepted. Discovery, JWKS,
/// revocation, and introspection are answered entirely inside authentication. Every
/// protocol endpoint is explicitly anonymous and excluded from the application OpenAPI
/// document.
/// </summary>
internal static class ProviderEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(ProviderDefaults.TokenPath, ExchangeAsync)
            .AllowAnonymous()
            .ExcludeFromDescription()
            .RequireRateLimiting(ProviderDefaults.TokenRateLimit)
            .WithMetadata(OAuthTokenEndpointMarker.Instance);

        endpoints.MapMethods(ProviderDefaults.UserInfoPath, [HttpMethods.Get, HttpMethods.Post], UserInfoAsync)
            .AllowAnonymous()
            .ExcludeFromDescription();

        AuthorizationEndpoints.Map(endpoints);
    }

    /// <summary>
    /// A code exchange or refresh OpenIddict accepted: the user is reloaded, a deleted
    /// user gets <c>invalid_grant</c>, and <c>catalog:admin</c> is filtered again against
    /// current administrator status.
    /// </summary>
    private static async Task<IResult> ExchangeAsync(
        HttpContext http,
        IDbContextFactory<AccountsDbContext> contexts,
        CancellationToken cancellationToken)
    {
        var request = http.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The token endpoint was reached without an OpenIddict request.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            return Refuse(Errors.UnsupportedGrantType, "The grant type is not supported.");
        }

        var stored = (await http.AuthenticateAsync(ProviderDefaults.ServerScheme)).Principal;
        if (stored is null)
        {
            return Refuse(Errors.InvalidGrant, "The grant is no longer valid.");
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var subject = await ProviderPrincipals.FindSubjectAsync(db, stored, cancellationToken);
        return subject is null
            ? Refuse(Errors.InvalidGrant, "The grant is no longer valid.")
            : Results.SignIn(ProviderPrincipals.Reissue(stored, subject), authenticationScheme: ProviderDefaults.ServerScheme);
    }

    /// <summary>
    /// UserInfo from the current user row: <c>sub</c>, plus <c>email</c> and
    /// <c>email_verified</c> with the <c>email</c> scope and <c>preferred_username</c>
    /// with the <c>profile</c> scope. A token whose user is gone gets the same empty-body
    /// <c>401</c> as an invalid token.
    /// </summary>
    private static async Task<IResult> UserInfoAsync(
        HttpContext http,
        IDbContextFactory<AccountsDbContext> contexts,
        CancellationToken cancellationToken)
    {
        var principal = (await http.AuthenticateAsync(ProviderDefaults.ServerScheme)).Principal;
        ProviderSubject? subject = null;
        if (principal is not null)
        {
            await using var db = await contexts.CreateDbContextAsync(cancellationToken);
            subject = await ProviderPrincipals.FindSubjectAsync(db, principal, cancellationToken);
        }

        if (principal is null || subject is null)
        {
            return Results.Challenge(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidToken,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The access token is not valid."
                }),
                [ProviderDefaults.ServerScheme]);
        }

        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [Claims.Subject] = subject.UserId.ToString("D")
        };
        if (principal.HasScope(ApiScopes.Email))
        {
            claims[Claims.Email] = subject.Email;
            claims[Claims.EmailVerified] = subject.EmailConfirmed;
        }

        if (principal.HasScope(ApiScopes.Profile))
        {
            claims[Claims.PreferredUsername] = subject.Email;
        }

        return Results.Json(claims);
    }

    private static IResult Refuse(string error, string description)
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

/// <summary>
/// Marks the <c>/oauth/token</c> endpoint, so a rate-limit refusal there is written as an
/// OAuth error (<c>temporarily_unavailable</c>) rather than Problem Details.
/// </summary>
internal sealed class OAuthTokenEndpointMarker
{
    public static OAuthTokenEndpointMarker Instance { get; } = new();

    private OAuthTokenEndpointMarker()
    {
    }
}
