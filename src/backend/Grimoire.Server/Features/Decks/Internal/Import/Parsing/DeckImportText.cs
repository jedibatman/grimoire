using System.Globalization;
using System.Text;

namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// The text rules the deck import parser applies: which characters count as whitespace in a
/// pattern and in a trim, how a header or file extension is lowercased, and how many grapheme
/// clusters the <c>.dek</c> sniff reads.
/// </summary>
internal static class DeckImportText
{
    /// <summary>
    /// ASCII whitespace for the card-line and metadata patterns: space, tab, line feed,
    /// vertical tab, form feed, and carriage return.
    /// </summary>
    public const string AsciiSpaceClass = @"[ \t\n\v\f\r]";

    /// <summary>
    /// Unicode whitespace for the header-prefix, print-hint, and category patterns: the
    /// separators (<c>\p{Z}</c>), the horizontal and vertical space characters, and U+180E.
    /// It differs from .NET's <c>\s</c> only by U+180E.
    /// </summary>
    public const string UnicodeSpaceClass =
        @"[\t\n\v\f\r \u0085\u00A0\u1680\u180E\u2000-\u200A\u2028\u2029\u202F\u205F\u3000]";

    /// <summary>The code points <see cref="Trim"/> removes: Unicode White_Space without U+180E.</summary>
    private static readonly char[] TrimCharacters =
    [
        '\t', '\n', '\v', '\f', '\r', ' ', '\u0085', '\u00A0', '\u1680',
        '\u2000', '\u2001', '\u2002', '\u2003', '\u2004', '\u2005', '\u2006', '\u2007', '\u2008', '\u2009', '\u200A',
        '\u2028', '\u2029', '\u202F', '\u205F', '\u3000'
    ];

    /// <summary>Removes leading and trailing Unicode White_Space, except U+180E.</summary>
    public static string Trim(string value) => value.Trim(TrimCharacters);

    /// <summary>
    /// Lowercases each code point by its lowercase mapping, plus SpecialCasing's one
    /// unconditional multi-code-point mapping (U+0130 to <c>i</c> and U+0307), with no
    /// final-sigma rule.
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
    /// ASCII-only lowercasing, the case folding of the case-insensitive ASCII patterns: only
    /// <c>A</c> to <c>Z</c> change.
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
    /// The first <paramref name="count"/> extended grapheme clusters, counted as
    /// <see cref="StringInfo"/> text elements.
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
