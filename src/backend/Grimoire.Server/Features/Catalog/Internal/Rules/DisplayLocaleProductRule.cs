using System.Collections.Frozen;
using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Display-locale resolution, ported from Phoenix <c>Grimoire.Localization</c>
/// (<c>resolve_locale/3</c>, <c>normalize_locale/1</c>, and
/// <c>accept_language_locale/1</c>) without the session step, which the target does not have.
/// </summary>
/// <remarks>
/// Phoenix quirks are kept on purpose: a range is split only on the exact, lowercase
/// <c>;q=</c>, so <c>en-GB; q=0.5</c> and <c>en-GB;Q=0.5</c> keep their parameters in
/// the tag; a <c>q=0</c> range is still a candidate; and <c>en_AU</c> maps to nothing
/// because only the hyphenated form takes the region path. The one difference is a
/// range with two or more <c>;q=</c> separators, which crashes Phoenix with a
/// <c>CaseClauseError</c>. The target treats its weight as malformed (0.0).
/// </remarks>
internal sealed class DisplayLocaleProductRule : IProductRule
{
    private const char LatinSmallLetterDotlessI = (char)0x0131;

    private static readonly FrozenSet<string> EnglishGreatBritainRegions =
        new[] { "GB", "IE", "AU", "NZ", "ZA" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The saved locale when it normalizes to a supported locale, then the
    /// <c>Accept-Language</c> header, then <see cref="DisplayLocales.EnglishUnitedStates"/>.
    /// </summary>
    public static string Resolve(string? savedLocale, string? acceptLanguage)
    {
        return NormalizeLocale(savedLocale) ??
               AcceptLanguageLocale(acceptLanguage) ??
               DisplayLocales.EnglishUnitedStates;
    }

    /// <summary>
    /// Trims, turns underscores into hyphens, lowercases, and accepts exactly
    /// <c>en-us</c> or <c>en-gb</c>. Anything else, including a bare <c>en</c>, is not
    /// a supported locale.
    /// </summary>
    public static string? NormalizeLocale(string? locale)
    {
        if (locale is null)
        {
            return null;
        }

        var parts = PhoenixWhitespace.Trim(locale)
            .Replace('_', '-')
            .ToLowerInvariant()
            .Split('-', 2);

        return parts switch
        {
            ["en", "us"] => DisplayLocales.EnglishUnitedStates,
            ["en", "gb"] => DisplayLocales.EnglishGreatBritain,
            _ => null
        };
    }

    /// <summary>
    /// Splits the header on commas, reads each <c>;q=</c> weight (1.0 when absent, 0.0
    /// when malformed), sorts by weight with ties kept in header order, and returns the
    /// first range that maps to a supported locale.
    /// </summary>
    public static string? AcceptLanguageLocale(string? header)
    {
        if (header is null)
        {
            return null;
        }

        var ranges = header
            .Split(',')
            .Select(static range => ParseLanguageRange(PhoenixWhitespace.Trim(range)));

        // OrderByDescending is stable, like Enum.sort_by(..., :desc).
        foreach (var (tag, _) in ranges.OrderByDescending(static range => range.Quality))
        {
            if (MapAcceptLanguageTag(tag) is { } locale)
            {
                return locale;
            }
        }

        return null;
    }

    private static (string Tag, double Quality) ParseLanguageRange(string range)
    {
        var pieces = range.Split(";q=");

        return pieces.Length switch
        {
            1 => (pieces[0], 1.0),
            2 => (pieces[0], ParseQuality(pieces[1])),
            _ => (pieces[0], 0.0)
        };
    }

    /// <summary>
    /// Elixir <c>Float.parse/1</c>: the longest prefix matching
    /// <c>[+-]?digits(.digits)?([eE][+-]?digits)?</c>, ignoring the rest. No prefix, or
    /// a value that overflows a double, is malformed and weighs 0.0.
    /// </summary>
    private static double ParseQuality(string text)
    {
        var index = 0;
        if (index < text.Length && text[index] is '+' or '-')
        {
            index++;
        }

        var integerStart = index;
        index = SkipDigits(text, index);
        if (index == integerStart)
        {
            return 0.0;
        }

        if (index + 1 < text.Length && text[index] == '.' && char.IsAsciiDigit(text[index + 1]))
        {
            index = SkipDigits(text, index + 1);
        }

        if (index < text.Length && text[index] is 'e' or 'E')
        {
            var exponent = index + 1;
            if (exponent < text.Length && text[exponent] is '+' or '-')
            {
                exponent++;
            }

            var exponentEnd = SkipDigits(text, exponent);
            if (exponentEnd > exponent)
            {
                index = exponentEnd;
            }
        }

        var value = double.Parse(text.AsSpan(0, index), NumberStyles.Float, CultureInfo.InvariantCulture);

        return double.IsFinite(value) ? value : 0.0;
    }

    private static int SkipDigits(string text, int index)
    {
        while (index < text.Length && char.IsAsciiDigit(text[index]))
        {
            index++;
        }

        return index;
    }

    private static string? MapAcceptLanguageTag(string tag)
    {
        if (NormalizeLocale(tag) is { } supported)
        {
            return supported;
        }

        if (tag.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
        {
            // Phoenix takes the second hyphen-separated piece of the untrimmed tag. Elixir's
            // String.upcase maps the dotless i to I, which ToUpperInvariant leaves alone; it
            // is the only non-ASCII character whose uppercase is a letter of a GB region.
            var region = tag
                .Replace('_', '-')
                .Split('-')[1]
                .Replace(LatinSmallLetterDotlessI, 'I')
                .ToUpperInvariant();

            return EnglishGreatBritainRegions.Contains(region)
                ? DisplayLocales.EnglishGreatBritain
                : DisplayLocales.EnglishUnitedStates;
        }

        return PhoenixWhitespace.Trim(tag).Equals("en", StringComparison.OrdinalIgnoreCase)
            ? DisplayLocales.EnglishUnitedStates
            : null;
    }
}
