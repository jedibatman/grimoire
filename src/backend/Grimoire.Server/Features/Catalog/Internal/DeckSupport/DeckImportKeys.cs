using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.DeckSupport;

/// <summary>
/// The in-memory normalizations of deck-list resolution. A name trims Unicode whitespace,
/// lowercases, rewrites a <c>/</c> or <c>//</c> separator with whitespace on both sides to
/// <c> // </c>, and collapses each ASCII whitespace run to one space. A set code trims and
/// uppercases; a collector number trims, drops leading <c>#</c> characters, and lowercases.
/// </summary>
internal static class DeckImportKeys
{
    /// <summary>The normalized form of an imported name, or of a stored Oracle or face name.</summary>
    public static string Name(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return CollapseAsciiWhitespace(SpaceSeparators(CatalogText.Downcase(UnicodeWhitespace.Trim(value))));
    }

    /// <summary>The set code as resolution compares it with <c>upper(set_code)</c>.</summary>
    public static string SetCode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return CatalogText.Upcase(UnicodeWhitespace.Trim(value));
    }

    /// <summary>The collector number as resolution compares it with <c>lower(collector_number)</c>.</summary>
    public static string CollectorNumber(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return CatalogText.Downcase(UnicodeWhitespace.Trim(value).TrimStart('#'));
    }

    /// <summary>True when the value holds something besides Unicode whitespace.</summary>
    public static bool IsPresent(string? value)
    {
        return value is not null && !CatalogText.IsBlank(value);
    }

    /// <summary>
    /// Rewrites every run of one or more whitespace characters, one or two <c>/</c>, and one or
    /// more whitespace characters to <c> // </c>. Whitespace here is Unicode whitespace, as the
    /// separator rule matches it.
    /// </summary>
    private static string SpaceSeparators(string value)
    {
        if (!value.Contains('/', StringComparison.Ordinal))
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        var index = 0;
        while (index < value.Length)
        {
            if (IsSeparatorWhitespace(value[index]) && TryMatchSeparator(value, index, out var end))
            {
                builder.Append(" // ");
                index = end;
                continue;
            }

            builder.Append(value[index]);
            index++;
        }

        return builder.ToString();
    }

    /// <summary>
    /// Matches <c>\s+/{1,2}\s+</c> at <paramref name="start"/>, greedily and leftmost first,
    /// with backtracking on the slash count as a regular expression would.
    /// </summary>
    private static bool TryMatchSeparator(string value, int start, out int end)
    {
        end = start;
        var position = start;
        while (position < value.Length && IsSeparatorWhitespace(value[position]))
        {
            position++;
        }

        var slashes = 0;
        while (position + slashes < value.Length && value[position + slashes] == '/' && slashes < 2)
        {
            slashes++;
        }

        for (var count = slashes; count >= 1; count--)
        {
            var after = position + count;
            if (after < value.Length && IsSeparatorWhitespace(value[after]))
            {
                while (after < value.Length && IsSeparatorWhitespace(value[after]))
                {
                    after++;
                }

                end = after;
                return true;
            }
        }

        return false;
    }

    private static bool IsSeparatorWhitespace(char value)
    {
        return char.IsWhiteSpace(value);
    }

    private static string CollapseAsciiWhitespace(string value)
    {
        var builder = new StringBuilder(value.Length);
        var inRun = false;
        foreach (var character in value)
        {
            if (character is ' ' or '\t' or '\n' or '\v' or '\f' or '\r')
            {
                if (!inRun)
                {
                    builder.Append(' ');
                    inRun = true;
                }

                continue;
            }

            builder.Append(character);
            inRun = false;
        }

        return builder.ToString();
    }
}
