using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Symbology;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Symbol tokens, ported from Phoenix <c>Grimoire.Catalog.Symbology</c> against the
/// embedded symbology copy.
/// </summary>
internal sealed partial class SymbolProductRule : IProductRule
{
    private static readonly Lazy<FrozenDictionary<string, CatalogKnownSymbolToken>> KnownSymbols =
        new(LoadKnownSymbols);

    /// <summary>
    /// The token for <paramref name="symbol"/>: every key the symbology copy carries for
    /// it, or the five-member default (its own text as the English description, mana
    /// representation, and no image or mana value) when the copy does not know it.
    /// </summary>
    public static CatalogSymbolToken Token(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        return KnownSymbols.Value.TryGetValue(symbol, out var known)
            ? known
            : CatalogSymbolToken.Unknown(symbol);
    }

    /// <summary>Each brace-delimited symbol in a mana cost, in order; none for no cost.</summary>
    public static IReadOnlyList<CatalogSymbolToken> ManaSymbols(string? manaCost)
    {
        return manaCost is null
            ? []
            : [.. SymbolPattern().Matches(manaCost).Select(static match => Token(match.Value))];
    }

    /// <summary>
    /// Phoenix <c>inline_segments/1</c>: the text split around brace-delimited symbols with
    /// empty pieces dropped. Any piece that starts with <c>{</c> is a symbol, as in
    /// Phoenix, even an unclosed brace left between matches.
    /// </summary>
    public static IReadOnlyList<CatalogOracleTextSegment> InlineSegments(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var pieces = new List<string>();
        var position = 0;
        foreach (Match match in SymbolPattern().Matches(text))
        {
            pieces.Add(text[position..match.Index]);
            pieces.Add(match.Value);
            position = match.Index + match.Length;
        }

        pieces.Add(text[position..]);

        return [.. pieces
            .Where(static piece => piece.Length > 0)
            .Select(static piece => piece[0] == '{'
                ? CatalogOracleTextSegment.ForSymbol(Token(piece))
                : CatalogOracleTextSegment.ForText(piece))];
    }

    /// <summary>
    /// One token per color identity entry, as <c>{X}</c>; an empty identity is the single
    /// colorless symbol <c>{C}</c>.
    /// </summary>
    public static IReadOnlyList<CatalogSymbolToken> ColorIdentitySymbols(IReadOnlyList<string> colorIdentity)
    {
        ArgumentNullException.ThrowIfNull(colorIdentity);

        return colorIdentity.Count == 0
            ? [Token("{C}")]
            : [.. colorIdentity.Select(static color => Token($"{{{color}}}"))];
    }

    // Elixir ~r/\{[^}]+\}/: the class excludes only the closing brace, so newlines and
    // opening braces may appear inside a match.
    [GeneratedRegex(@"\{[^}]+\}", RegexOptions.CultureInvariant)]
    private static partial Regex SymbolPattern();

    private static FrozenDictionary<string, CatalogKnownSymbolToken> LoadKnownSymbols()
    {
        using var document = JsonDocument.Parse(SymbologyDocument.Utf8Json);
        var symbols = new Dictionary<string, CatalogKnownSymbolToken>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.EnumerateArray())
        {
            var symbol = entry.GetProperty("symbol").GetString()!;

            // Map.new/2 keeps the last entry for a repeated symbol.
            symbols[symbol] = new CatalogKnownSymbolToken(
                symbol,
                OptionalString(entry, "svg_uri"),
                OptionalString(entry, "english"),
                entry.GetProperty("represents_mana").GetBoolean(),
                OptionalDouble(entry, "cmc"),
                OptionalBoolean(entry, "appears_in_mana_costs"),
                OptionalStrings(entry, "colors"),
                OptionalBoolean(entry, "funny"),
                OptionalStrings(entry, "gatherer_alternates"),
                OptionalBoolean(entry, "hybrid"),
                OptionalString(entry, "loose_variant"),
                OptionalDouble(entry, "mana_value"),
                OptionalString(entry, "object"),
                OptionalBoolean(entry, "phyrexian"),
                OptionalBoolean(entry, "transposable"));
        }

        return symbols.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static string? OptionalString(JsonElement entry, string key)
    {
        return entry.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static double? OptionalDouble(JsonElement entry, string key)
    {
        return entry.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : null;
    }

    private static bool? OptionalBoolean(JsonElement entry, string key)
    {
        return entry.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;
    }

    private static string[]? OptionalStrings(JsonElement entry, string key)
    {
        return entry.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array
            ? [.. value.EnumerateArray().Select(static item => item.GetString()!)]
            : null;
    }
}
