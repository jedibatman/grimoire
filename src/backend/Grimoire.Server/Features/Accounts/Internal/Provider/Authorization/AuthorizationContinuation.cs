using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.Features.Accounts.Internal.Provider.Authorization;

/// <summary>Which authorization path a stored request came in on; it resumes on the same one.</summary>
internal enum AuthorizationPathKind
{
    OpenId,
    OAuth
}

/// <summary>
/// An authorization request kept while the browser signs in (design Decision 12): the
/// path it came in on and the query rebuilt from the OpenIddict-validated parameters,
/// without <c>prompt</c> or <c>max_age</c>.
/// </summary>
internal sealed record StoredAuthorizationRequest(AuthorizationPathKind Path, string Query, DateTimeOffset StoredAt)
{
    /// <summary>The relative URL that re-dispatches the request through the authorization endpoint.</summary>
    public string Location => (Path == AuthorizationPathKind.OAuth
        ? ProviderDefaults.AuthorizationAliasPath
        : ProviderDefaults.AuthorizationPath) + Query;
}

/// <summary>Why a request could not be stored, or a cookie could not be used.</summary>
internal enum ContinuationRefusal
{
    None,
    RequestTooLarge,
    RepeatedParameter,
    Missing,
    Invalid,
    Expired
}

/// <summary>
/// The <c>grimoire_authorize_continuation</c> cookie (design Decision 12): Data
/// Protection–protected under its own purpose, HttpOnly, <c>SameSite=Lax</c> so it
/// survives the cross-site return from an upstream provider, sent only to
/// <c>/openid/authorize/continue</c>, and valid for 15 minutes. Each anonymous
/// authorization request overwrites it, so the most recent request wins.
/// </summary>
internal sealed class AuthorizationContinuationCookie(IDataProtectionProvider dataProtection, TimeProvider time)
{
    public const string CookieName = "grimoire_authorize_continuation";
    public const string ProtectorPurpose = "Grimoire.Accounts.AuthorizeContinuation.v1";

    /// <summary>The largest encoded query (without the leading <c>?</c>) that is stored.</summary>
    public const int MaxQueryLength = 2048;

    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);

    /// <summary>A protected cookie value longer than this is refused before it is unprotected.</summary>
    private const int MaxCookieLength = 4096;

    private const int PayloadVersion = 1;

    private static readonly string[] DroppedParameters = [Parameters.Prompt, Parameters.MaxAge];

    private readonly IDataProtector _protector = dataProtection.CreateProtector(ProtectorPurpose);

    /// <summary>
    /// Rebuilds <paramref name="request"/> for storage. Every parameter comes from the
    /// validated OpenIddict request, but the raw query decides repetition, because
    /// OpenIddict folds a repeated parameter into one array value.
    /// </summary>
    public ContinuationRefusal TryCreate(
        HttpRequest http,
        OpenIddictRequest request,
        out StoredAuthorizationRequest? stored)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(request);

        stored = null;
        if (http.Query.Any(static parameter => parameter.Value.Count > 1))
        {
            return ContinuationRefusal.RepeatedParameter;
        }

        var kept = new List<KeyValuePair<string, string?>>();
        foreach (var (name, value) in request.GetParameters())
        {
            if (DroppedParameters.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            // The raw-query check above already refused every repeated name, so each
            // parameter here holds one string.
            kept.Add(new KeyValuePair<string, string?>(name, (string?)value ?? string.Empty));
        }

        var query = QueryString.Create(kept).ToUriComponent();
        if (query.Length - 1 > MaxQueryLength)
        {
            return ContinuationRefusal.RequestTooLarge;
        }

        stored = new StoredAuthorizationRequest(PathKind(http.Path), query, time.GetUtcNow());
        return ContinuationRefusal.None;
    }

    /// <summary>Writes the cookie, replacing any earlier continuation.</summary>
    public void Write(HttpContext context, StoredAuthorizationRequest stored)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(stored);

        var payload = JsonSerializer.SerializeToUtf8Bytes(new Payload(
            PayloadVersion,
            stored.Path == AuthorizationPathKind.OAuth ? "oauth" : "openid",
            stored.Query,
            stored.StoredAt.ToUnixTimeSeconds()));
        var value = WebEncoders.Base64UrlEncode(_protector.Protect(payload));
        context.Response.Cookies.Append(CookieName, value, Options(context, Lifetime));
    }

    /// <summary>
    /// Reads and clears the cookie. A missing, tampered, foreign, malformed, or expired
    /// value is refused; the cookie is cleared either way, so it is used at most once.
    /// </summary>
    public ContinuationRefusal TryTake(HttpContext context, out StoredAuthorizationRequest? stored)
    {
        ArgumentNullException.ThrowIfNull(context);

        stored = null;
        var present = context.Request.Cookies.TryGetValue(CookieName, out var value);
        context.Response.Cookies.Delete(CookieName, Options(context, maxAge: null));
        if (!present || string.IsNullOrEmpty(value))
        {
            return ContinuationRefusal.Missing;
        }

        if (value.Length > MaxCookieLength)
        {
            return ContinuationRefusal.Invalid;
        }

        Payload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(WebEncoders.Base64UrlDecode(value)));
        }
        catch (Exception exception) when (exception is CryptographicException or FormatException or JsonException)
        {
            return ContinuationRefusal.Invalid;
        }

        if (payload is not { Version: PayloadVersion, Query: { } query } ||
            !query.StartsWith('?') ||
            query.Length - 1 > MaxQueryLength ||
            ParsePath(payload.Path) is not { } path)
        {
            return ContinuationRefusal.Invalid;
        }

        var storedAt = DateTimeOffset.FromUnixTimeSeconds(payload.StoredAt);
        var age = time.GetUtcNow() - storedAt;
        if (age > Lifetime || age < -TimeSpan.FromMinutes(1))
        {
            return ContinuationRefusal.Expired;
        }

        stored = new StoredAuthorizationRequest(path, query, storedAt);
        return ContinuationRefusal.None;
    }

    private static AuthorizationPathKind PathKind(PathString path)
    {
        return path.StartsWithSegments(ProviderDefaults.AuthorizationAliasPath, StringComparison.OrdinalIgnoreCase)
            ? AuthorizationPathKind.OAuth
            : AuthorizationPathKind.OpenId;
    }

    private static AuthorizationPathKind? ParsePath(string? value)
    {
        return value switch
        {
            "openid" => AuthorizationPathKind.OpenId,
            "oauth" => AuthorizationPathKind.OAuth,
            _ => null
        };
    }

    private static CookieOptions Options(HttpContext context, TimeSpan? maxAge)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = ProviderDefaults.AuthorizationContinuePath,
            IsEssential = true,
            MaxAge = maxAge
        };
    }

    private sealed record Payload(
        [property: JsonPropertyName("v")] int Version,
        [property: JsonPropertyName("p")] string? Path,
        [property: JsonPropertyName("q")] string? Query,
        [property: JsonPropertyName("t")] long StoredAt);
}

/// <summary>The fixed reason codes the diagnostics and the error page use for a refusal.</summary>
internal static class ContinuationRefusals
{
    public static string Code(ContinuationRefusal refusal)
    {
        return refusal switch
        {
            ContinuationRefusal.RequestTooLarge => "request_too_large",
            ContinuationRefusal.RepeatedParameter => "repeated_parameter",
            ContinuationRefusal.Missing => "continuation_missing",
            ContinuationRefusal.Invalid => "continuation_invalid",
            ContinuationRefusal.Expired => "continuation_expired",
            _ => "unknown"
        };
    }
}
