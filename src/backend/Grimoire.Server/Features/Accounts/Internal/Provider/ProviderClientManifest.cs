using System.Text.RegularExpressions;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider;

/// <summary>
/// One <c>Identity:Clients:&lt;clientId&gt;</c> entry as configured (design Decisions 11
/// and 12). Unknown keys are refused, so a misspelled setting cannot silently drop a
/// redirect URI or a scope.
/// </summary>
internal sealed class ProviderClientManifestEntry
{
    public string? DisplayName { get; set; }

    /// <summary><c>public</c> or <c>confidential</c>.</summary>
    public string? Type { get; set; }

    /// <summary>
    /// For a confidential client, the name of the environment variable that holds its
    /// secret. The secret itself is never configuration.
    /// </summary>
    public string? SecretVariable { get; set; }

    /// <summary>Paths resolved as URIs against the issuer origin, never joined as strings.</summary>
    public List<string> RedirectUris { get; set; } = [];

    /// <summary>Scopes the client may request; each one of <see cref="ApiScopes.All"/>.</summary>
    public List<string> Scopes { get; set; } = [];

    public bool AllowRefreshTokens { get; set; }

    /// <summary>Introspection requires client authentication, so only a confidential client may have it.</summary>
    public bool AllowIntrospection { get; set; }
}

/// <summary>A validated manifest client, ready to reconcile.</summary>
internal sealed record ProviderClientDefinition(
    string ClientId,
    string DisplayName,
    bool Confidential,
    string? Secret,
    IReadOnlyList<Uri> RedirectUris,
    IReadOnlyList<string> Scopes,
    bool AllowRefreshTokens,
    bool AllowIntrospection)
{
    public string ClientType => Confidential ? ClientTypes.Confidential : ClientTypes.Public;

    /// <summary>
    /// Sets every non-secret field the manifest owns, replacing what the descriptor held:
    /// application type <c>web</c>, no per-client settings (so no stored <c>tkn_lft:*</c>
    /// lifetime can outlast the provider's ceilings), implicit consent, the redirect URIs, authorization, token, and revocation endpoint
    /// permissions (plus introspection when allowed), the authorization-code grant (plus
    /// refresh tokens when allowed), response type <c>code</c>, one scope permission per
    /// non-<c>openid</c> scope, and the PKCE requirement.
    /// </summary>
    public void Apply(OpenIddictApplicationDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        descriptor.ClientId = ClientId;
        descriptor.DisplayName = DisplayName;
        descriptor.ApplicationType = ApplicationTypes.Web;
        descriptor.ClientType = ClientType;
        descriptor.ConsentType = ConsentTypes.Implicit;
        descriptor.Settings.Clear();

        descriptor.RedirectUris.Clear();
        descriptor.RedirectUris.UnionWith(RedirectUris);
        descriptor.PostLogoutRedirectUris.Clear();

        descriptor.Permissions.Clear();
        descriptor.Permissions.UnionWith([
            Permissions.Endpoints.Authorization,
            Permissions.Endpoints.Token,
            Permissions.Endpoints.Revocation,
            Permissions.GrantTypes.AuthorizationCode,
            Permissions.ResponseTypes.Code]);
        if (AllowRefreshTokens)
        {
            descriptor.Permissions.Add(Permissions.GrantTypes.RefreshToken);
        }

        if (AllowIntrospection)
        {
            descriptor.Permissions.Add(Permissions.Endpoints.Introspection);
        }

        // openid needs no scope permission in OpenIddict; offline_access follows the
        // refresh-token grant permission and is never advertised.
        foreach (var scope in Scopes.Where(static scope => scope != ApiScopes.OpenId))
        {
            descriptor.Permissions.Add(Permissions.Prefixes.Scope + scope);
        }

        descriptor.Requirements.Clear();
        descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
    }
}

/// <summary>
/// Reads and validates the client manifest. Any problem refuses <c>migrate</c> with
/// <c>target_client_manifest_invalid</c> before any DDL. Messages name the setting
/// class, never a configured value or secret.
/// </summary>
internal static partial class ProviderClientManifest
{
    public const string RefusalReason = "target_client_manifest_invalid";
    public const string ClientsSection = "Identity:Clients";
    public const string IssuerKey = "Identity:Issuer";

    private const int MaximumRedirectUris = 16;

    public static IReadOnlyList<ProviderClientDefinition> Read(
        IConfiguration configuration,
        Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var issuerValue = configuration[IssuerKey];
        if (!AccountsOptionsValidator.IsUsableIssuer(issuerValue))
        {
            throw Refuse(
                "Identity:Issuer is required for migrate and must be an absolute http or https origin with no path; " +
                "plain http is allowed only for a loopback host.");
        }

        var issuer = new Uri(issuerValue!, UriKind.Absolute);
        var definitions = new List<ProviderClientDefinition>();
        foreach (var client in configuration.GetSection(ClientsSection).GetChildren())
        {
            definitions.Add(ReadClient(client, issuer, environment));
        }

        return definitions;
    }

    private static ProviderClientDefinition ReadClient(
        IConfigurationSection section,
        Uri issuer,
        Func<string, string?> environment)
    {
        var clientId = section.Key;
        if (!ClientIdPattern().IsMatch(clientId))
        {
            throw Refuse("Identity:Clients has a client ID that is not 1 to 100 letters, digits, '.', '_', '~', or '-'.");
        }

        ProviderClientManifestEntry entry;
        try
        {
            entry = section.Get<ProviderClientManifestEntry>(static binder => binder.ErrorOnUnknownConfiguration = true)
                ?? new ProviderClientManifestEntry();
        }
        catch (InvalidOperationException)
        {
            throw Refuse("Identity:Clients has a client with an unknown or malformed setting.");
        }

        if (string.IsNullOrWhiteSpace(entry.DisplayName) || entry.DisplayName.Length > 200)
        {
            throw Refuse("Identity:Clients has a client without a display name of at most 200 characters.");
        }

        var confidential = entry.Type switch
        {
            ClientTypes.Public => false,
            ClientTypes.Confidential => true,
            _ => throw Refuse("Identity:Clients has a client whose Type is not 'public' or 'confidential'.")
        };

        string? secret = null;
        if (confidential)
        {
            if (string.IsNullOrEmpty(entry.SecretVariable) || !VariableNamePattern().IsMatch(entry.SecretVariable))
            {
                throw Refuse("Identity:Clients has a confidential client without a valid SecretVariable name.");
            }

            secret = environment(entry.SecretVariable);
            if (string.IsNullOrWhiteSpace(secret))
            {
                throw Refuse("Identity:Clients has a confidential client whose secret environment variable is unset or blank.");
            }
        }
        else if (!string.IsNullOrEmpty(entry.SecretVariable) || entry.AllowIntrospection)
        {
            throw Refuse("Identity:Clients has a public client with a SecretVariable or introspection; both need a confidential client.");
        }

        if (entry.RedirectUris.Count is 0 or > MaximumRedirectUris)
        {
            throw Refuse($"Identity:Clients has a client without 1 to {MaximumRedirectUris} redirect URIs.");
        }

        var redirects = new List<Uri>();
        foreach (var path in entry.RedirectUris)
        {
            var redirect = ResolveRedirect(issuer, path)
                ?? throw Refuse("Identity:Clients has a redirect URI that is not an absolute path under the issuer origin.");
            if (!redirects.Contains(redirect))
            {
                redirects.Add(redirect);
            }
        }

        if (entry.Scopes.Count == 0 ||
            entry.Scopes.Any(static scope => !ApiScopes.All.Contains(scope, StringComparer.Ordinal)))
        {
            throw Refuse("Identity:Clients has a client without scopes, or with a scope the provider does not advertise.");
        }

        return new ProviderClientDefinition(
            clientId,
            entry.DisplayName,
            confidential,
            secret,
            redirects,
            [.. entry.Scopes.Distinct(StringComparer.Ordinal)],
            entry.AllowRefreshTokens,
            entry.AllowIntrospection);
    }

    /// <summary>
    /// Resolves <paramref name="path"/> as a URI reference against the issuer, so the
    /// issuer's trailing slash can never double. Only an absolute path without a query,
    /// fragment, dot segment, backslash, or whitespace is accepted, and the result must
    /// keep the issuer origin and the path exactly.
    /// </summary>
    internal static Uri? ResolveRedirect(Uri issuer, string? path)
    {
        if (string.IsNullOrEmpty(path) ||
            path.Length > 512 ||
            path[0] != '/' ||
            path.StartsWith("//", StringComparison.Ordinal) ||
            path.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character) ||
                character is '\\' or '?' or '#') ||
            path.Split('/').Any(static segment => segment is "." or ".." || segment.Contains('%', StringComparison.Ordinal)) ||
            !Uri.TryCreate(issuer, path, out var resolved))
        {
            return null;
        }

        return resolved.GetLeftPart(UriPartial.Authority) == issuer.GetLeftPart(UriPartial.Authority) &&
               string.Equals(resolved.AbsolutePath, path, StringComparison.Ordinal)
            ? resolved
            : null;
    }

    private static TargetConfigurationRefusedException Refuse(string message)
    {
        return new TargetConfigurationRefusedException(RefusalReason, message);
    }

    [GeneratedRegex("^[A-Za-z0-9._~-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex ClientIdPattern();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,127}$", RegexOptions.CultureInvariant)]
    private static partial Regex VariableNamePattern();
}
