using System.Text;

namespace Grimoire.Server.Http;

/// <summary>
/// Local-only return paths and link-token routes (design Decisions 5 and 21). One rule
/// set governs the return-path refusal, the <c>no-store</c> header on token-path shell
/// responses, and the browser's cold-load strip; <c>tests/Fixtures/return-path-vectors.json</c>
/// holds the vectors both stacks test against.
/// </summary>
public static class TargetReturnPaths
{
    /// <summary>The local default every refused value falls back to.</summary>
    public const string Default = "/";

    public const int MaxLength = 512;

    /// <summary>The only return path accepted under <c>/openid/</c> or <c>/oauth/</c>.</summary>
    public const string AuthorizationContinuePath = "/openid/authorize/continue";

    /// <summary>The three link-token routes, as segment prefixes followed by one token segment.</summary>
    private static readonly string[][] TokenRoutePrefixes =
    [
        ["users", "log-in"],
        ["users", "settings", "confirm-email"],
        ["users", "external-identities", "confirm"]
    ];

    /// <summary>
    /// The token-free confirmation route that shares the magic-link prefix. Like Vue
    /// Router, which matches the raw path, only the literal segment (in any case) names
    /// it; an encoded spelling such as <c>conf%69rm</c> stays a token.
    /// </summary>
    private const string MagicLinkConfirmSegment = "confirm";

    /// <summary>Returns <paramref name="value"/> when it is acceptable, otherwise <see cref="Default"/>.</summary>
    public static string Sanitize(string? value)
    {
        return IsAcceptable(value) ? value! : Default;
    }

    /// <summary>
    /// A value is accepted only when every rule holds: it starts with a single <c>/</c>
    /// not followed by <c>/</c> or <c>\</c>; it contains no <c>\</c>; no path segment
    /// is <c>.</c> or <c>..</c>, raw or percent-encoded; it contains no control
    /// character, raw or percent-encoded; it is at most 512 characters; it is not a
    /// link-token route; and under <c>/openid</c> or <c>/oauth</c>, raw or with an
    /// encoded <c>/</c> or <c>\</c> after the root, it is exactly
    /// <see cref="AuthorizationContinuePath"/>. A malformed percent-encoding is refused.
    /// </summary>
    public static bool IsAcceptable(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > MaxLength || value[0] != '/')
        {
            return false;
        }

        if (value.Length > 1 && value[1] is '/' or '\\')
        {
            return false;
        }

        if (value.Contains('\\', StringComparison.Ordinal))
        {
            return false;
        }

        if (!TryDecode(value, out var decoded) || decoded.Any(char.IsControl))
        {
            return false;
        }

        var path = PathPart(value);
        if (!TryDecodeSegments(path, out var segments) ||
            segments.Any(static segment => segment is "." or ".."))
        {
            return false;
        }

        // The protocol root is read from the decoded first segment up to any decoded
        // slash or backslash, so /openid%2Fauthorize is under /openid like /openid/authorize.
        if (segments.Length > 0 && IsProtocolRoot(segments[0].Split('/', '\\')[0]))
        {
            return string.Equals(value, AuthorizationContinuePath, StringComparison.Ordinal);
        }

        return !IsLinkTokenPath(path);
    }

    /// <summary>
    /// Whether <paramref name="path"/> (no query or fragment) names a link-token route:
    /// split on <c>/</c> first, percent-decode each segment, compare case-insensitively,
    /// and ignore one trailing slash. A segment that cannot be decoded is compared raw,
    /// so a malformed token segment still counts (and <see cref="IsAcceptable"/> refuses
    /// the whole value separately).
    /// </summary>
    public static bool IsLinkTokenPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/')
        {
            return false;
        }

        var raw = RawSegments(path);
        var segments = new string[raw.Length];
        for (var index = 0; index < raw.Length; index++)
        {
            segments[index] = TryDecode(raw[index], out var decoded) ? decoded : raw[index];
        }

        foreach (var prefix in TokenRoutePrefixes)
        {
            if (segments.Length != prefix.Length + 1 || segments[^1].Length == 0)
            {
                continue;
            }

            var matches = true;
            for (var index = 0; index < prefix.Length; index++)
            {
                if (!string.Equals(segments[index], prefix[index], StringComparison.OrdinalIgnoreCase))
                {
                    matches = false;
                    break;
                }
            }

            if (!matches)
            {
                continue;
            }

            if (prefix.Length == 2 &&
                string.Equals(raw[^1], MagicLinkConfirmSegment, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        return false;
    }

    private static bool IsProtocolRoot(string segment)
    {
        return string.Equals(segment, "openid", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(segment, "oauth", StringComparison.OrdinalIgnoreCase);
    }

    private static string PathPart(string value)
    {
        var end = value.IndexOfAny(['?', '#']);
        return end < 0 ? value : value[..end];
    }

    /// <summary>The raw segments after the leading slash, without one trailing empty segment.</summary>
    private static string[] RawSegments(string path)
    {
        var segments = path[1..].Split('/');
        return segments.Length > 1 && segments[^1].Length == 0 ? segments[..^1] : segments;
    }

    private static bool TryDecodeSegments(string path, out string[] decoded)
    {
        var raw = RawSegments(path);
        decoded = new string[raw.Length];
        for (var index = 0; index < raw.Length; index++)
        {
            if (!TryDecode(raw[index], out var segment))
            {
                decoded = [];
                return false;
            }

            decoded[index] = segment;
        }

        return true;
    }

    /// <summary>
    /// Strict percent-decoding, as JavaScript's <c>decodeURIComponent</c> does it: every
    /// <c>%</c> starts two hex digits, and the decoded bytes must be valid UTF-8.
    /// </summary>
    private static bool TryDecode(string value, out string decoded)
    {
        if (!value.Contains('%', StringComparison.Ordinal))
        {
            decoded = value;
            return true;
        }

        var builder = new StringBuilder(value.Length);
        var bytes = new List<byte>();
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var index = 0;
        while (index < value.Length)
        {
            if (value[index] != '%')
            {
                builder.Append(value[index]);
                index++;
                continue;
            }

            bytes.Clear();
            while (index < value.Length && value[index] == '%')
            {
                if (index + 2 >= value.Length ||
                    !Uri.IsHexDigit(value[index + 1]) ||
                    !Uri.IsHexDigit(value[index + 2]))
                {
                    decoded = string.Empty;
                    return false;
                }

                bytes.Add((byte)((Uri.FromHex(value[index + 1]) << 4) | Uri.FromHex(value[index + 2])));
                index += 3;
            }

            try
            {
                builder.Append(strict.GetString([.. bytes]));
            }
            catch (DecoderFallbackException)
            {
                decoded = string.Empty;
                return false;
            }
        }

        decoded = builder.ToString();
        return true;
    }
}
