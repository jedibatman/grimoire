using System.Globalization;
using System.Text;

namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// The Elixir string functions the deck import parser depends on, reproduced exactly
/// (migrate-decks-and-import design Decision 6): <c>String.trim/1</c>,
/// <c>String.downcase/1</c>, <c>String.slice/3</c> over grapheme clusters, and the two
/// <c>\s</c> classes of Erlang's PCRE2 (ASCII without the <c>u</c> flag, Unicode with it).
/// </summary>
internal static class DeckImportElixirText
{
    /// <summary>
    /// PCRE2's <c>\s</c> without the <c>u</c> flag: ASCII space, tab, line feed, vertical
    /// tab, form feed, and carriage return. Used in every ported pattern without <c>u</c>.
    /// </summary>
    public const string AsciiSpaceClass = @"[ \t\n\v\f\r]";

    /// <summary>
    /// PCRE2's <c>\s</c> with the <c>u</c> flag (UCP): <c>\p{Z}</c>, <c>\h</c>, and
    /// <c>\v</c>. It differs from .NET's <c>\s</c> by U+180E, which PCRE2's <c>\h</c> keeps.
    /// </summary>
    public const string UnicodeSpaceClass =
        @"[\t\n\v\f\r \u0085\u00A0\u1680\u180E\u2000-\u200A\u2028\u2029\u202F\u205F\u3000]";

    /// <summary>
    /// The code points <c>String.trim/1</c> removes: Unicode White_Space without U+180E.
    /// Checked against Elixir 1.19.5 on OTP 28.
    /// </summary>
    private static readonly char[] TrimCharacters =
    [
        '\t', '\n', '\v', '\f', '\r', ' ', '\u0085', '\u00A0', '\u1680',
        '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006', '\u2007', '\u2008', '\u2009', '\u200A',
        '\u2028', '\u2029', '\u202F', '\u205F', '\u3000'
    ];

    /// <summary><c>String.trim/1</c>.</summary>
    public static string Trim(string value) => value.Trim(TrimCharacters);

    /// <summary>
    /// <c>String.downcase/1</c> in its default mode: each code point's lowercase mapping,
    /// with SpecialCasing's one unconditional multi-code-point mapping (U+0130 to
    /// <c>i</c> and U+0307), and no final-sigma rule.
    /// </summary>
    public static string Downcase(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var rune in value.EnumerateRunes())
        {
            if (rune.Value == 0x0130)
            {
                builder.Append("i\u0307");
                continue;
            }

            builder.Append(Rune.ToLowerInvariant(rune));
        }

        return builder.ToString();
    }

    /// <summary>
    /// ASCII-only lowercasing, the case folding of a PCRE2 pattern with <c>i</c> and no
    /// <c>u</c>: only <c>A</c> to <c>Z</c> change.
    /// </summary>
    public static string AsciiDowncase(string value) =>
        string.Create(value.Length, value, static (span, source) =>
        {
            for (var index = 0; index < source.Length; index++)
            {
                var character = source[index];
                span[index] = character is >= 'A' and <= 'Z' ? (char)(character + 32) : character;
            }
        });

    /// <summary>
    /// <c>String.slice(value, 0, count)</c>: the first <paramref name="count"/> extended
    /// grapheme clusters, counted as <see cref="StringInfo"/> text elements.
    /// </summary>
    public static string SliceGraphemes(string value, int count)
    {
        var index = 0;
        for (var taken = 0; taken < count && index < value.Length; taken++)
        {
            index += StringInfo.GetNextTextElementLength(value, index);
        }

        return value[..index];
    }
}
