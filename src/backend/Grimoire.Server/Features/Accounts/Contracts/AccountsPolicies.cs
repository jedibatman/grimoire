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
    /// request resolved, never from a claim or browser state.
    /// </summary>
    public const string InternalAdministrator = "InternalAdministrator";

    /// <summary>
    /// The premium analytics capability. The product tier comes from the persisted user
    /// the request resolved, never from a claim or browser state.
    /// </summary>
    public const string AnalyticsCapability = "ProductCapability:analytics";

    /// <summary>Every policy name Accounts registers.</summary>
    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        AuthenticatedUser,
        InternalAdministrator,
        AnalyticsCapability
    };
}
