using System.Globalization;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Signals;

/// <summary>
/// The refresh signal evaluation bounds, ported from Phoenix <c>RefreshSignalEvaluation</c>
/// and <c>RefreshSignals</c>: a reason of at most 280 graphemes and an error of at most 500,
/// each cut to one fewer grapheme plus "…"; at most 8 signal keys and 64 set codes.
/// </summary>
internal static class CatalogSignalText
{
    public const int MaxReasonLength = 280;
    public const int MaxErrorLength = 500;
    public const int MaxSignalKeys = 8;
    public const int MaxSetCodes = 64;

    public const string Ellipsis = "…";

    /// <summary>Phoenix <c>truncate_reason/1</c>.</summary>
    public static string? BoundReason(string? reason) => Truncate(reason, MaxReasonLength);

    /// <summary>Phoenix <c>truncate_error/1</c>.</summary>
    public static string? BoundError(string? error) => Truncate(error, MaxErrorLength);

    /// <summary>
    /// <c>truncate_text/2</c>: text of at most <paramref name="max"/> graphemes
    /// (<c>String.length/1</c>) is kept; longer text keeps its first <c>max - 1</c>
    /// graphemes and gains "…".
    /// </summary>
    public static string? Truncate(string? text, int max)
    {
        if (text is null)
        {
            return null;
        }

        var info = new StringInfo(text);
        return info.LengthInTextElements <= max
            ? text
            : info.SubstringByTextElements(0, max - 1) + Ellipsis;
    }

    /// <summary>
    /// <c>normalize_signal_keys/1</c>: strings only, trimmed, blanks dropped, deduplicated,
    /// sorted in binary order, and capped at <see cref="MaxSignalKeys"/>.
    /// </summary>
    public static string[] NormalizeSignalKeys(IEnumerable<string?>? keys)
    {
        return Normalize(keys, upcase: false, MaxSignalKeys);
    }

    /// <summary>
    /// <c>normalize_set_codes/1</c>: strings only, trimmed, blanks dropped, uppercased,
    /// deduplicated, sorted in binary order, and capped at <see cref="MaxSetCodes"/>.
    /// </summary>
    public static string[] NormalizeSetCodes(IEnumerable<string?>? codes)
    {
        return Normalize(codes, upcase: true, MaxSetCodes);
    }

    private static string[] Normalize(IEnumerable<string?>? values, bool upcase, int max)
    {
        if (values is null)
        {
            return [];
        }

        return
        [
            .. values
                .OfType<string>()
                .Select(UnicodeWhitespace.Trim)
                .Where(static value => value.Length != 0)
                .Select(value => upcase ? CatalogText.Upcase(value) : value)
                .Distinct(StringComparer.Ordinal)
                .Order(CatalogText.BinaryComparer)
                .Take(max)
        ];
    }
}
