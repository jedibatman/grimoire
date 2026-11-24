namespace Grimoire.Server.Features.Accounts.Internal.Sessions;

/// <summary>Fixed names and lifetimes of browser sessions.</summary>
internal static class AccountSessionDefaults
{
    /// <summary>The Accounts session authentication scheme.</summary>
    public const string Scheme = "GrimoireSession";

    /// <summary>The default policy scheme that selects a scheme by path.</summary>
    public const string PathPolicyScheme = "GrimoirePath";

    /// <summary>The scheme for every path no other scheme owns: it never authenticates.</summary>
    public const string NoResultScheme = "GrimoireNoResult";

    /// <summary>The session cookie name.</summary>
    public const string CookieName = "grimoire_session";

    /// <summary>
    /// The only path space the session cookie authenticates. <c>/api/v1</c>, the protocol
    /// paths, and everything else never see a session principal.
    /// </summary>
    public static readonly PathString AppApiPath = new("/app-api");

    public const string ProtectorPurpose = "Grimoire.Accounts.BrowserSession.v1";

    public const int KeyBytes = 32;

    /// <summary>Each session row expires this long after its own creation.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    /// <summary>A row at least this old is replaced on its next authenticated request.</summary>
    public static readonly TimeSpan ReissueAge = TimeSpan.FromDays(7);

    /// <summary>Settings calls need an authentication no older than this.</summary>
    public static readonly TimeSpan RecentAuthentication = TimeSpan.FromMinutes(10);
}

/// <summary>The fixed <c>authentication_method</c> values.</summary>
internal static class AuthenticationMethods
{
    public const string MagicLink = "magic_link";
    public const string Password = "password";

    public static string External(string providerSlug) => $"external:{providerSlug}";
}
