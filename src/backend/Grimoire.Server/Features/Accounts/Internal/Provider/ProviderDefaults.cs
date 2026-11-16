using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// The fixed shape of the target OpenIddict provider (design Decision 12): the baseline
/// endpoint paths, the scheme names, which endpoints pass through to Accounts code, and
/// the token lifetimes (OD-4).
/// </summary>
internal static class ProviderDefaults
{
    /// <summary>The discovery <c>authorization_endpoint</c>.</summary>
    public const string AuthorizationPath = "/openid/authorize";

    /// <summary>An accepted alias of <see cref="AuthorizationPath"/>; never advertised.</summary>
    public const string AuthorizationAliasPath = "/oauth/authorize";

    /// <summary>
    /// The target-only resume path. It is not an OpenIddict endpoint: it reads the
    /// continuation cookie and redirects to the stored authorization request.
    /// </summary>
    public const string AuthorizationContinuePath = "/openid/authorize/continue";

    public const string TokenPath = "/oauth/token";
    public const string RevocationPath = "/oauth/revoke";
    public const string IntrospectionPath = "/oauth/introspect";
    public const string UserInfoPath = "/openid/userinfo";
    public const string JsonWebKeySetPath = "/openid/jwks";
    public const string ConfigurationPath = "/.well-known/openid-configuration";

    /// <summary>
    /// The OpenIddict server scheme. Passthrough endpoints authenticate it to read the
    /// validated request's principal, and sign in, forbid, or challenge through it.
    /// </summary>
    public const string ServerScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    /// <summary>
    /// The bearer validation scheme for <c>/api/v1/**</c>. It accepts only access tokens
    /// and checks each token's stored entry and authorization.
    /// </summary>
    public const string ValidationScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;

    /// <summary>
    /// The authorization endpoints pass through to <c>AuthorizationEndpoints</c> after
    /// OpenIddict validates the request: the client, redirect URI, PKCE, and scopes.
    /// </summary>
    public const bool AuthorizationEndpointPassthrough = true;

    /// <summary>
    /// The token endpoint passes through after OpenIddict validates the grant, so each
    /// code exchange and refresh reloads the user and re-filters <c>catalog:admin</c>.
    /// </summary>
    public const bool TokenEndpointPassthrough = true;

    /// <summary>UserInfo passes through, so its claims come from the current user row.</summary>
    public const bool UserInfoEndpointPassthrough = true;

    /// <summary>The <c>/oauth/token</c> rate-limit policy (design Decision 17).</summary>
    public const string TokenRateLimit = "accounts-oauth-token";

    public static readonly TimeSpan AuthorizationCodeLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan IdentityTokenLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan RefreshTokenLifetime = TimeSpan.FromDays(14);

    /// <summary>
    /// Expired and redeemed entries are pruned only once they are older than this, so a
    /// redeemed refresh token stays stored long enough for reuse detection.
    /// </summary>
    public static TimeSpan PruneAge => RefreshTokenLifetime > TimeSpan.FromDays(14)
        ? RefreshTokenLifetime
        : TimeSpan.FromDays(14);
}
