namespace Grimoire.Server.Features.Accounts.Contracts;

/// <summary>
/// The seven OAuth scopes the target provider advertises and grants (design Decision 12),
/// the baseline inventory. <c>offline_access</c> is not one of them: the provider grants it
/// internally to clients permitted the refresh-token grant and never shows it to a client.
/// </summary>
public static class ApiScopes
{
    public const string OpenId = "openid";
    public const string Profile = "profile";
    public const string Email = "email";
    public const string CardsRead = "cards:read";
    public const string CardsWrite = "cards:write";
    public const string CatalogRead = "catalog:read";

    /// <summary>Granted only to internal administrators, at authorization and on every refresh.</summary>
    public const string CatalogAdmin = "catalog:admin";

    /// <summary>Every advertised scope, in the baseline order.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        OpenId,
        Profile,
        Email,
        CardsRead,
        CardsWrite,
        CatalogRead,
        CatalogAdmin
    ];
}
