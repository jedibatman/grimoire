using System.Text.RegularExpressions;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Filter-option ordering and type extraction, ported from Phoenix
/// <c>rarity_sort_key/1</c>, <c>top_level_types_from_type_line/1</c>, and
/// <c>list_mtg_card_type_filter_options/0</c>.
/// </summary>
internal sealed partial class FilterOptionProductRule : IProductRule
{
    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\u000B', '\f', '\r'];

    /// <summary>common, uncommon, rare, mythic, special, then the rest in binary order.</summary>
    public static IReadOnlyList<string> SortRarities(IEnumerable<string> rarities)
    {
        ArgumentNullException.ThrowIfNull(rarities);

        return [.. rarities
            .Distinct(StringComparer.Ordinal)
            .OrderBy(RarityBucket)
            .ThenBy(static rarity => rarity, CatalogText.BinaryComparer)];
    }

    /// <summary>
    /// The capitalized words (<c>^[A-Z][a-z]+$</c>, ASCII) before the first em dash
    /// surrounded by ASCII whitespace, from every type line, distinct and in binary order.
    /// </summary>
    public static IReadOnlyList<string> TopLevelTypes(IEnumerable<string?> typeLines)
    {
        ArgumentNullException.ThrowIfNull(typeLines);

        return [.. typeLines
            .SelectMany(TypesOf)
            .Distinct(StringComparer.Ordinal)
            .Order(CatalogText.BinaryComparer)];
    }

    /// <summary>The top-level types of one type line, in order.</summary>
    public static IEnumerable<string> TypesOf(string? typeLine)
    {
        if (typeLine is null)
        {
            return [];
        }

        var beforeDash = SubtypeSeparator().Split(typeLine, 2)[0];
        return beforeDash
            .Split(AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries)
            .Where(static word => TopLevelWord().IsMatch(word));
    }

    private static int RarityBucket(string rarity)
    {
        return rarity switch
        {
            "common" => 0,
            "uncommon" => 1,
            "rare" => 2,
            "mythic" => 3,
            "special" => 4,
            _ => 5
        };
    }

    // Elixir ~r/\s+—\s+/ without Unicode mode: \s is ASCII whitespace only.
    [GeneratedRegex("[ \\t\\n\\x0B\\f\\r]+—[ \\t\\n\\x0B\\f\\r]+", RegexOptions.CultureInvariant)]
    private static partial Regex SubtypeSeparator();

    // PCRE $ also matches before a final line feed, which a whitespace-split word never has.
    [GeneratedRegex("^[A-Z][a-z]+$", RegexOptions.CultureInvariant)]
    private static partial Regex TopLevelWord();
}
