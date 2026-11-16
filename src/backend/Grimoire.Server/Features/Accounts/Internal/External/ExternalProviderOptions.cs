using System.Text.RegularExpressions;

namespace Grimoire.Server.Features.Accounts.Internal.External;

/// <summary>
/// One upstream OpenID Connect provider under <c>Identity:ExternalProviders:&lt;slug&gt;</c>
/// (design Decision 9, OD-1). Session status and settings expose only its slug and
/// label, never the authority or the client.
/// </summary>
internal sealed class ExternalProviderOptions
{
    /// <summary>The provider's issuer base URL, whose discovery document the handler reads.</summary>
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Required unless <see cref="ClientAuthenticationMethod"/> is <c>none</c>.</summary>
    public string? ClientSecret { get; set; }

    /// <summary>
    /// <c>client_secret_basic</c> (the OpenID Connect default), <c>client_secret_post</c>,
    /// or <c>none</c> for a public client. Unset means <c>client_secret_basic</c> with a
    /// secret and <c>none</c> without one.
    /// </summary>
    public string? ClientAuthenticationMethod { get; set; }

    /// <summary>Space-separated; unset means <c>openid profile email</c>. Must include <c>openid</c>.</summary>
    public string? Scopes { get; set; }

    /// <summary>The display label the browser shows, for example on the approval page.</summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>The fixed client-authentication methods a provider may use at its token endpoint.</summary>
internal static class ExternalClientAuthentication
{
    public const string Basic = "client_secret_basic";
    public const string Post = "client_secret_post";
    public const string None = "none";

    public static string Resolve(ExternalProviderOptions provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return string.IsNullOrEmpty(provider.ClientAuthenticationMethod)
            ? string.IsNullOrEmpty(provider.ClientSecret) ? None : Basic
            : provider.ClientAuthenticationMethod;
    }
}

/// <summary>
/// Provider configuration rules, checked when web starts (design Decision 9): a
/// lower-case slug that is safe in a path and a log, an absolute <c>https</c>
/// authority (plain <c>http</c> only for a loopback host), never Grimoire's own issuer,
/// a client ID, a known client-authentication method with a secret exactly when it
/// needs one, the <c>openid</c> scope, and a short label.
/// </summary>
internal static partial class ExternalProviderRules
{
    public const int MaxSlugLength = 32;
    public const int MaxLabelLength = 64;
    public const string DefaultScopes = "openid profile email";

    public static bool IsSlug(string? value)
    {
        return value is { Length: > 0 and <= MaxSlugLength } && Slug().IsMatch(value);
    }

    public static IReadOnlyList<string> Scopes(ExternalProviderOptions provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return (string.IsNullOrWhiteSpace(provider.Scopes) ? DefaultScopes : provider.Scopes)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Whether the authority's host is loopback, the only case that may use plain <c>http</c>.</summary>
    public static bool HasLoopbackAuthority(ExternalProviderOptions provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        return Uri.TryCreate(provider.Authority, UriKind.Absolute, out var authority) &&
               AccountsOptionsValidator.IsLoopback(authority.Host);
    }

    public static IEnumerable<string> Validate(AccountsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        foreach (var (slug, provider) in options.ExternalProviders)
        {
            var name = $"Identity:ExternalProviders:{(IsSlug(slug) ? slug : "<invalid>")}";
            if (!IsSlug(slug))
            {
                yield return "Identity:ExternalProviders keys must be lower-case slugs of letters, digits, and inner hyphens, " +
                             $"at most {MaxSlugLength} characters.";
                continue;
            }

            if (provider is null)
            {
                yield return $"{name} must configure a provider.";
                continue;
            }

            if (!IsUsableAuthority(provider.Authority))
            {
                yield return $"{name}:Authority must be an absolute https URL with no query, fragment, or user info; " +
                             "plain http is allowed only for a loopback host.";
            }
            else if (IsOwnIssuer(provider.Authority, options.Issuer))
            {
                yield return $"{name}:Authority must not be Grimoire's own issuer.";
            }

            if (string.IsNullOrWhiteSpace(provider.ClientId))
            {
                yield return $"{name}:ClientId is required.";
            }

            var method = ExternalClientAuthentication.Resolve(provider);
            var hasSecret = !string.IsNullOrEmpty(provider.ClientSecret);
            if (method is not (ExternalClientAuthentication.Basic or ExternalClientAuthentication.Post or ExternalClientAuthentication.None))
            {
                yield return $"{name}:ClientAuthenticationMethod must be client_secret_basic, client_secret_post, or none.";
            }
            else if (hasSecret != (method != ExternalClientAuthentication.None))
            {
                yield return $"{name}:ClientSecret is required for client_secret_basic and client_secret_post and refused for none.";
            }

            if (!Scopes(provider).Contains("openid", StringComparer.Ordinal))
            {
                yield return $"{name}:Scopes must include openid.";
            }

            if (string.IsNullOrWhiteSpace(provider.Label) ||
                provider.Label.Length > MaxLabelLength ||
                provider.Label.Any(char.IsControl))
            {
                yield return $"{name}:Label is required, at most {MaxLabelLength} characters, with no control characters.";
            }
        }
    }

    private static bool IsUsableAuthority(string? value)
    {
        if (string.IsNullOrEmpty(value) ||
            value.Any(static character => char.IsWhiteSpace(character) || char.IsControl(character)) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment) ||
            !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        return uri.Scheme == "https" || AccountsOptionsValidator.IsLoopback(uri.Host);
    }

    /// <summary>
    /// The authority names Grimoire's own issuer: the same scheme and port, and the same
    /// host, or two loopback hosts, which reach the same local server.
    /// </summary>
    private static bool IsOwnIssuer(string authority, string issuer)
    {
        if (!Uri.TryCreate(authority, UriKind.Absolute, out var upstream) ||
            !Uri.TryCreate(issuer, UriKind.Absolute, out var own))
        {
            return false;
        }

        var sameHost = string.Equals(upstream.Host, own.Host, StringComparison.OrdinalIgnoreCase) ||
                       (AccountsOptionsValidator.IsLoopback(upstream.Host) && AccountsOptionsValidator.IsLoopback(own.Host));
        return sameHost &&
               string.Equals(upstream.Scheme, own.Scheme, StringComparison.OrdinalIgnoreCase) &&
               upstream.Port == own.Port;
    }

    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$", RegexOptions.CultureInvariant)]
    private static partial Regex Slug();
}
