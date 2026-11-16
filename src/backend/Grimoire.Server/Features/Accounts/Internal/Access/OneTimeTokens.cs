using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace Grimoire.Server.Features.Accounts.Internal.Access;

/// <summary>
/// One-time link tokens (design Decision 6): 32 random bytes delivered URL-safe base64,
/// stored only as their SHA-256 digest, bound to a purpose and an email.
/// </summary>
internal static class OneTimeTokens
{
    public const int TokenBytes = 32;

    /// <summary>The 43-character unpadded base64url form of 32 bytes.</summary>
    public const int EncodedLength = 43;

    public const string MagicLinkPurpose = "magic_link";

    /// <summary>An email-change link: bound to the account's prior email, mailed to the proposed one.</summary>
    public const string EmailChangePurpose = "email_change";

    /// <summary>An external-identity approval: bound to the account's current email, mailed to it.</summary>
    public const string ExternalApprovalPurpose = "external_approval";

    public static readonly TimeSpan MagicLinkLifetime = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan ExternalApprovalLifetime = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan EmailChangeLifetime = TimeSpan.FromDays(7);

    public static (string Encoded, byte[] Digest) Create()
    {
        var token = RandomNumberGenerator.GetBytes(TokenBytes);
        return (WebEncoders.Base64UrlEncode(token), SHA256.HashData(token));
    }

    /// <summary>The digest of a presented token, or <c>null</c> when it is malformed.</summary>
    public static byte[]? DigestOf(string? encoded)
    {
        if (encoded is null || encoded.Length != EncodedLength)
        {
            return null;
        }

        try
        {
            var token = WebEncoders.Base64UrlDecode(encoded);
            return token.Length == TokenBytes ? SHA256.HashData(token) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>The bounded <c>jsonb</c> payload of a magic link: only the validated return path.</summary>
internal sealed record MagicLinkPayload([property: JsonPropertyName("returnUrl")] string ReturnUrl)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static MagicLinkPayload? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<MagicLinkPayload>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>The bounded <c>jsonb</c> payload of an email-change link: only the proposed, normalized email.</summary>
internal sealed record EmailChangePayload([property: JsonPropertyName("email")] string Email)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static EmailChangePayload? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<EmailChangePayload>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// The bounded <c>jsonb</c> payload of an external-identity approval (design Decision 6):
/// the provider slug, issuer, subject, email, verification flag, and validated return
/// path only, never the returned claims map.
/// </summary>
internal sealed record ExternalApprovalPayload(
    [property: JsonPropertyName("provider")] string Provider,
    [property: JsonPropertyName("issuer")] string Issuer,
    [property: JsonPropertyName("subject")] string Subject,
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("emailVerified")] bool EmailVerified,
    [property: JsonPropertyName("returnUrl")] string ReturnUrl)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static ExternalApprovalPayload? FromJson(string? json)
    {
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            var payload = JsonSerializer.Deserialize<ExternalApprovalPayload>(json);
            return payload is { Provider: { Length: > 0 }, Issuer: { Length: > 0 }, Subject: { Length: > 0 } }
                ? payload
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
