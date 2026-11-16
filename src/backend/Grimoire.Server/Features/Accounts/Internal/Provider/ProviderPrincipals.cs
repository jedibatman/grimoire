using System.Security.Claims;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// The current state of the user a provider principal is about, read from
/// <c>public.users</c> on every authorization, code exchange, refresh, and UserInfo call.
/// </summary>
/// <param name="UserId">The internal user identifier, which is the <c>sub</c>.</param>
/// <param name="EmailConfirmed">Whether <c>email_verified</c> is asserted as <c>true</c>.</param>
/// <param name="IsAdministrator">Whether <c>catalog:admin</c> may be granted.</param>
internal sealed record ProviderSubject(Guid UserId, string Email, bool EmailConfirmed, bool IsAdministrator);

/// <summary>
/// Builds every principal the provider signs in (design Decision 12), so the
/// authorization endpoint and the token endpoint apply one rule set:
/// <list type="bullet">
/// <item><c>sub</c> is the internal user identifier and <c>auth_time</c> comes from the session;</item>
/// <item><c>catalog:admin</c> is granted only to an internal administrator, and is removed
/// again on a refresh when the user is no longer one;</item>
/// <item><c>offline_access</c> is added for any client permitted the refresh-token grant,
/// whether or not the client asked for it, so a refresh token is issued; the provider
/// hides it from every client-visible scope list;</item>
/// <item>access tokens carry only <c>sub</c>, scopes, and protocol claims. Email and profile
/// claims go only to the ID token, and only when their scope is granted.</item>
/// </list>
/// </summary>
internal static class ProviderPrincipals
{
    /// <summary>The authentication type of every provider identity.</summary>
    public static readonly string AuthenticationType = TokenValidationParameters.DefaultAuthenticationType;

    /// <summary>The current user row behind <paramref name="userId"/>, or <c>null</c> when it no longer exists.</summary>
    public static async Task<ProviderSubject?> FindSubjectAsync(
        AccountsDbContext db,
        Guid userId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);

        return await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(static user => new ProviderSubject(user.Id, user.Email, user.ConfirmedAt != null, user.IsAdmin))
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <summary>The subject named by a stored principal's <c>sub</c>, or <c>null</c> when it is missing, malformed, or gone.</summary>
    public static Task<ProviderSubject?> FindSubjectAsync(
        AccountsDbContext db,
        ClaimsPrincipal principal,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return Guid.TryParse(principal.GetClaim(Claims.Subject), out var userId)
            ? FindSubjectAsync(db, userId, cancellationToken)
            : Task.FromResult<ProviderSubject?>(null);
    }

    /// <summary>
    /// The scopes to grant from the scopes OpenIddict already validated: every advertised
    /// scope requested, without <c>catalog:admin</c> unless <paramref name="isAdministrator"/>,
    /// and never <c>offline_access</c>, which <see cref="Create"/> adds from the client's
    /// permissions instead.
    /// </summary>
    public static IReadOnlyList<string> FilterScopes(IEnumerable<string> requestedScopes, bool isAdministrator)
    {
        ArgumentNullException.ThrowIfNull(requestedScopes);

        var requested = requestedScopes.ToHashSet(StringComparer.Ordinal);
        return ApiScopes.All
            .Where(scope => requested.Contains(scope) && (isAdministrator || scope != ApiScopes.CatalogAdmin))
            .ToArray();
    }

    /// <summary>Whether the client may use the refresh-token grant, which decides <c>offline_access</c>.</summary>
    public static async Task<bool> ClientMayRefreshAsync(
        IOpenIddictApplicationManager applications,
        string clientId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(applications);
        ArgumentException.ThrowIfNullOrEmpty(clientId);

        var application = await applications.FindByClientIdAsync(clientId, cancellationToken);
        return application is not null &&
               await applications.HasPermissionAsync(application, Permissions.GrantTypes.RefreshToken, cancellationToken);
    }

    /// <summary>
    /// A new principal for an authorization-endpoint sign-in. <paramref name="grantedScopes"/>
    /// must come from <see cref="FilterScopes"/>; <paramref name="authenticatedAt"/> is the
    /// session's authentication time.
    /// </summary>
    public static ClaimsPrincipal Create(
        ProviderSubject subject,
        IEnumerable<string> grantedScopes,
        DateTimeOffset authenticatedAt,
        bool clientMayRefresh)
    {
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(grantedScopes);

        var identity = new ClaimsIdentity(AuthenticationType, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.AuthenticationTime, authenticatedAt.ToUnixTimeSeconds());

        var scopes = FilterScopes(grantedScopes, subject.IsAdministrator).ToList();
        if (clientMayRefresh)
        {
            scopes.Add(Scopes.OfflineAccess);
        }

        identity.SetScopes(scopes);
        ApplySubject(identity, subject);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>
    /// The principal for a code exchange or refresh: the stored principal's claims,
    /// including OpenIddict's private claims (the authorization, presenters, and token
    /// identifiers), with the subject's claims refreshed from <paramref name="subject"/>
    /// and <c>catalog:admin</c> filtered again. <c>offline_access</c> and
    /// <c>auth_time</c> are kept as stored.
    /// </summary>
    public static ClaimsPrincipal Reissue(ClaimsPrincipal stored, ProviderSubject subject)
    {
        ArgumentNullException.ThrowIfNull(stored);
        ArgumentNullException.ThrowIfNull(subject);

        var identity = new ClaimsIdentity(stored.Claims, AuthenticationType, Claims.Name, Claims.Role);
        var scopes = FilterScopes(stored.GetScopes(), subject.IsAdministrator).ToList();
        if (stored.HasScope(Scopes.OfflineAccess))
        {
            scopes.Add(Scopes.OfflineAccess);
        }

        identity.SetScopes(scopes);
        ApplySubject(identity, subject);
        return new ClaimsPrincipal(identity);
    }

    /// <summary>
    /// Where each claim goes. OpenIddict's private claims are handled by OpenIddict and
    /// need no destination; any other claim not listed here is dropped from every token.
    /// </summary>
    public static IEnumerable<string> GetDestinations(Claim claim, ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(principal);

        switch (claim.Type)
        {
            case Claims.Subject:
                yield return Destinations.AccessToken;
                yield return Destinations.IdentityToken;
                break;
            case Claims.AuthenticationTime:
                yield return Destinations.IdentityToken;
                break;
            case Claims.Email or Claims.EmailVerified when principal.HasScope(ApiScopes.Email):
                yield return Destinations.IdentityToken;
                break;
            case Claims.PreferredUsername when principal.HasScope(ApiScopes.Profile):
                yield return Destinations.IdentityToken;
                break;
        }
    }

    private static void ApplySubject(ClaimsIdentity identity, ProviderSubject subject)
    {
        identity.SetClaim(Claims.Subject, subject.UserId.ToString("D"));
        identity.SetClaim(Claims.Email, subject.Email);
        identity.SetClaim(Claims.EmailVerified, subject.EmailConfirmed);
        identity.SetClaim(Claims.PreferredUsername, subject.Email);

        var principal = new ClaimsPrincipal(identity);
        identity.SetDestinations(claim => GetDestinations(claim, principal));
    }
}
