namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>
/// Elixir's <c>String.trim/1</c>: the 25 Unicode <c>White_Space</c> characters. Unlike
/// .NET's parameterless <see cref="string.Trim()"/>, it keeps U+001C through U+001F, U+180E,
/// U+200B, and U+FEFF. The position-key vectors pin every member of the set and every
/// near miss.
/// </summary>
internal static class AnalyticsText
{
    private static readonly char[] Whitespace =
    [
        '\u0009', '\u000A', '\u000B', '\u000C', '\u000D', '\u0020', '\u0085', '\u00A0',
        '\u1680', '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006',
        '\u2007', '\u2008', '\u2009', '\u200A', '\u2028', '\u2029', '\u202F', '\u205F',
        '\u3000'
    ];

    public static string Trim(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Trim(Whitespace);
    }
}
