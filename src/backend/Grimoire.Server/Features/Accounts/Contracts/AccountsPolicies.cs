namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>
/// The named server-side authorization policies Accounts publishes (design Decision 13).
/// A feature endpoint declares one of these, or explicit anonymous access; the fallback
/// policy denies an endpoint that declares neither.
/// </summary>
public static class AccountsPolicies
{
    /// <summary>
    /// A signed-in browser user, authenticated only by the Accounts session scheme. A
    /// bearer token never satisfies it.
    /// </summary>
    public const string AuthenticatedUser = "AuthenticatedUser";

    /// <summary>
    /// An internal administrator. Administrator status comes from the persisted user the
    /// request resolved, never from a claim or browser state. It names no scheme: the
    /// path decides, so it reads the session user on <c>/app-api/**</c> and the bearer
    /// token's user on <c>/api/v1/**</c>.
    /// </summary>
    public const string InternalAdministrator = "InternalAdministrator";

    /// <summary>
    /// The premium analytics capability. The product tier comes from the persisted user
    /// the request resolved, never from a claim or browser state.
    /// </summary>
    public const string AnalyticsCapability = "ProductCapability:analytics";

    /// <summary>The prefix of the seven bearer scope policies, <c>ApiScope:&lt;scope&gt;</c>.</summary>
    public const string ApiScopePrefix = "ApiScope:";

    /// <summary>
    /// A bearer access token, authenticated only by the OpenIddict validation scheme on
    /// <c>/api/v1/**</c>, that grants <c>openid</c>, for a user that still exists. A
    /// browser session never satisfies it, nor does any scope policy below.
    /// </summary>
    public const string ApiScopeOpenId = ApiScopePrefix + ApiScopes.OpenId;

    /// <summary>A bearer token granting <c>profile</c>; see <see cref="ApiScopeOpenId"/>.</summary>
    public const string ApiScopeProfile = ApiScopePrefix + ApiScopes.Profile;

    /// <summary>A bearer token granting <c>email</c>; see <see cref="ApiScopeOpenId"/>.</summary>
    public const string ApiScopeEmail = ApiScopePrefix + ApiScopes.Email;

    /// <summary>A bearer token granting <c>cards:read</c>; see <see cref="ApiScopeOpenId"/>.</summary>
    public const string ApiScopeCardsRead = ApiScopePrefix + ApiScopes.CardsRead;

    /// <summary>A bearer token granting <c>cards:write</c>; see <see cref="ApiScopeOpenId"/>.</summary>
    public const string ApiScopeCardsWrite = ApiScopePrefix + ApiScopes.CardsWrite;

    /// <summary>A bearer token granting <c>catalog:read</c>; see <see cref="ApiScopeOpenId"/>.</summary>
    public const string ApiScopeCatalogRead = ApiScopePrefix + ApiScopes.CatalogRead;

    /// <summary>
    /// A bearer token granting <c>catalog:admin</c>; see <see cref="ApiScopeOpenId"/>. The
    /// scope alone is not administrator status: an administrator operation also declares
    /// <see cref="InternalAdministrator"/>, which reads the persisted user.
    /// </summary>
    public const string ApiScopeCatalogAdmin = ApiScopePrefix + ApiScopes.CatalogAdmin;

    /// <summary>The <c>ApiScope:&lt;scope&gt;</c> policy for each advertised scope, in <see cref="ApiScopes.All"/> order.</summary>
    public static IReadOnlyList<string> ApiScopePolicies { get; } =
    [
        ApiScopeOpenId,
        ApiScopeProfile,
        ApiScopeEmail,
        ApiScopeCardsRead,
        ApiScopeCardsWrite,
        ApiScopeCatalogRead,
        ApiScopeCatalogAdmin
    ];

    /// <summary>Every policy name Accounts registers.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(
        [AuthenticatedUser, InternalAdministrator, AnalyticsCapability, .. ApiScopePolicies],
        StringComparer.Ordinal);

    /// <summary>The <c>ApiScope:&lt;scope&gt;</c> policy for one of the seven advertised scopes.</summary>
    /// <exception cref="ArgumentException"><paramref name="scope"/> is not an advertised scope.</exception>
    public static string ForApiScope(string scope)
    {
        if (!ApiScopes.All.Contains(scope, StringComparer.Ordinal))
        {
            throw new ArgumentException($"'{scope}' is not an advertised scope.", nameof(scope));
        }

        return ApiScopePrefix + scope;
    }
}
