using System.Collections.Immutable;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Compilation.Seed;

/// <summary>
/// Reads the committed catalog seed without a stack: it streams the gzip print array one print at
/// a time, skips a print with no top-level or an empty <c>oracle_id</c>, which is every reversible print (the
/// import takes its Oracle ID from its faces, but the card's facts come from its other prints), keeps the first
/// print of each Oracle card, and requires every later print to agree with it on the fact fields
/// and on Commander legality. Facts map field for field as the server maps a stored payload
/// (<c>CatalogDeckCards.Facts</c>), and face names as the import derives them; the card-facts
/// agreement fixture holds both sides to that.
/// </summary>
internal static class CatalogSeedReader
{
    public static string SeedDirectory => Path.Combine(RepositoryPaths.Root, "src", "catalog-seed", "mtg");

    public static string CardsPath => Path.Combine(SeedDirectory, "default_cards_seed.json.gz");

    public static string ManifestPath => Path.Combine(SeedDirectory, "default_cards_seed_manifest.json");

    private static readonly Lazy<ImmutableArray<CatalogCardFacts>> Committed = new(() => CommanderLegalCards(CardsPath));

    /// <summary>The committed seed's Commander-legal cards, read once per test run.</summary>
    public static ImmutableArray<CatalogCardFacts> CommittedCommanderLegalCards => Committed.Value;

    /// <summary>
    /// Every Commander-legal Oracle card of a gzip print array, ordered by Oracle ID.
    /// </summary>
    /// <exception cref="InvalidOperationException">Two prints of one Oracle card disagree on a compared field.</exception>
    public static ImmutableArray<CatalogCardFacts> CommanderLegalCards(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        return CommanderLegalCards(gzip);
    }

    /// <inheritdoc cref="CommanderLegalCards(string)"/>
    public static ImmutableArray<CatalogCardFacts> CommanderLegalCards(Stream prints)
    {
        var first = new Dictionary<string, (CatalogCardFacts Facts, string Key)>(StringComparer.Ordinal);
        foreach (var print in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(prints).ToBlockingEnumerable())
        {
            if (print.ValueKind != JsonValueKind.Object || !print.TryGetProperty("oracle_id", out var oracle) || oracle.ValueKind != JsonValueKind.String || oracle.GetString() is not { Length: > 0 })
            {
                continue;
            }

            var facts = Facts(print);
            var key = AgreementKey(facts);
            if (!first.TryGetValue(facts.OracleCardId, out var kept))
            {
                first.Add(facts.OracleCardId, (facts, key));
            }
            else if (kept.Key != key)
            {
                throw new InvalidOperationException($"Prints of {facts.OracleCardId} ({facts.Name}) disagree on their facts or Commander legality.");
            }
        }

        return
        [
            .. first.Values
                .Select(static entry => entry.Facts)
                .Where(static facts => CommanderLegality(facts) == "legal")
                .OrderBy(static facts => facts.OracleCardId, StringComparer.Ordinal),
        ];
    }

    /// <summary>A print's facts, as <c>CatalogDeckCards.Facts</c> maps a stored payload.</summary>
    public static CatalogCardFacts Facts(JsonElement print) => new()
    {
        OracleCardId = Guid.Parse(String(print, "oracle_id")!, CultureInfo.InvariantCulture).ToString("D", CultureInfo.InvariantCulture),
        Name = String(print, "name")!,
        FaceNames = FaceNames(print),
        Layout = String(print, "layout"),
        OracleText = String(print, "oracle_text"),
        Power = String(print, "power"),
        Toughness = String(print, "toughness"),
        Loyalty = String(print, "loyalty"),
        Defense = String(print, "defense"),
        Keywords = Get(print, "keywords") is { ValueKind: JsonValueKind.Array } keywords
            ? [.. keywords.EnumerateArray().Where(static item => item.ValueKind == JsonValueKind.String).Select(static item => item.GetString()!)]
            : null,
        ColorIdentity = Get(print, "color_identity") switch
        {
            null => [],
            { ValueKind: JsonValueKind.Array } items =>
                [.. items.EnumerateArray().Select(static item => item.ValueKind == JsonValueKind.String ? item.GetString()! : item.GetRawText())],
            _ => null,
        },
        Legalities = Get(print, "legalities") is { ValueKind: JsonValueKind.Object } legalities
            ? SortedKeyed.From(legalities.EnumerateObject()
                .Where(static format => format.Value.ValueKind == JsonValueKind.String)
                .Select(static format => KeyValuePair.Create(format.Name, format.Value.GetString()!)))
            : null,
        Cmc = Get(print, "cmc") is { ValueKind: JsonValueKind.Number } cmc && cmc.TryGetDecimal(out var value) ? value : null,
        PayloadName = String(print, "name"),
        PayloadManaCost = String(print, "mana_cost"),
        PayloadTypeLine = String(print, "type_line"),
        CardFaces = Get(print, "card_faces") is { ValueKind: JsonValueKind.Array } faces
            ? [.. faces.EnumerateArray().Select(static face => new CatalogCardFace
            {
                Name = String(face, "name"),
                ManaCost = String(face, "mana_cost"),
                TypeLine = String(face, "type_line"),
                OracleText = String(face, "oracle_text"),
            })]
            : null,
    };

    /// <summary>The card's stored Commander legality, or null.</summary>
    public static string? CommanderLegality(CatalogCardFacts facts) =>
        facts.Legalities is { } legalities && legalities.TryGetValue("commander", out var legality) ? legality : null;

    /// <summary>Each face's string name, without repeats, in order; none without faces.</summary>
    private static ImmutableArray<string> FaceNames(JsonElement print)
    {
        if (Get(print, "card_faces") is not { ValueKind: JsonValueKind.Array } faces)
        {
            return [];
        }

        var names = ImmutableArray.CreateBuilder<string>();
        foreach (var face in faces.EnumerateArray())
        {
            if (String(face, "name") is { } name && !names.Contains(name, StringComparer.Ordinal))
            {
                names.Add(name);
            }
        }

        return names.ToImmutable();
    }

    /// <summary>The facts every print must agree on: all of them but legalities, plus Commander legality.</summary>
    private static string AgreementKey(CatalogCardFacts facts) =>
        JsonSerializer.Serialize(facts with { Legalities = null }) + "|" + CommanderLegality(facts);

    private static JsonElement? Get(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : null;

    private static string? String(JsonElement element, string key) =>
        Get(element, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
}
