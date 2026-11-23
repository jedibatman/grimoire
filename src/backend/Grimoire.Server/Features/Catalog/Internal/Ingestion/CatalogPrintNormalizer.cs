using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// One normalized print: the business columns of a <c>catalog_prints</c> row, as Phoenix
/// <c>print_row/4</c> builds them. <c>catalog_import_id</c>, <c>inserted_at</c>, and
/// <c>updated_at</c> are the database half's. <see cref="VariationRootPrintId"/> is the
/// streaming value; the variation pass replaces it (see <see cref="CatalogFinalizePlan"/>).
/// </summary>
/// <param name="Payload">
/// The element's raw JSON bytes, lent from the reader's buffer and valid only while
/// <see cref="ICatalogPrintSink.WriteAsync"/> runs.
/// </param>
internal sealed record NormalizedCatalogPrint(
    Guid Id,
    Guid OracleCardId,
    string Game,
    string Provider,
    string Name,
    IReadOnlyList<string> FaceNames,
    string SetCode,
    string SetName,
    string CollectorNumber,
    DateOnly? ReleasedAt,
    string? SetType,
    string? Layout,
    string? Rarity,
    decimal? PriceUsd,
    decimal? PriceUsdFoil,
    decimal? PriceUsdEtched,
    decimal? PriceEur,
    decimal? PriceEurFoil,
    decimal? PriceTix,
    bool IsNonfoilAvailable,
    bool IsFoilAvailable,
    bool IsEtchedAvailable,
    string? ScryfallUri,
    string? ImageUri,
    string SearchText,
    string? ParentSetCode,
    string? IconSvgUri,
    string? StandardReleaseRootCode,
    bool IsStandardFamilyPrint,
    bool IsVariation,
    Guid? VariationOfPrintId,
    Guid VariationRootPrintId,
    ReadOnlyMemory<byte> Payload);

/// <summary>
/// Phoenix <c>Dataset.missing_required_fields/1</c> and <c>print_row/4</c>, with the
/// helpers they call (<c>face_names/1</c>, <c>image_uri/1</c>, <c>search_text/2</c>,
/// <c>price_value/2</c>, <c>finish_available?/2</c>, and the variation fields).
/// </summary>
/// <remarks>
/// Where Phoenix would raise (a non-object <c>prices</c>, an unparsable price) or its
/// insert would fail (a malformed UUID, a non-string text column), normalization throws
/// <see cref="CatalogSourceFormatException"/>, which fails the import as it did there.
/// </remarks>
internal static class CatalogPrintNormalizer
{
    private static readonly string[] RequiredFields = ["id", "oracle_id", "name", "set", "collector_number"];

    /// <summary>
    /// The required fields that are absent, not strings, or empty, in Phoenix's order.
    /// An empty result means the payload is valid.
    /// </summary>
    public static IReadOnlyList<string> MissingRequiredFields(ProviderPayload payload)
    {
        List<string>? missing = null;
        foreach (var field in RequiredFields)
        {
            if (payload.Get(field) is not { ValueKind: JsonValueKind.String } value || value.ValueEquals(string.Empty))
            {
                (missing ??= []).Add(field);
            }
        }

        return missing ?? (IReadOnlyList<string>)[];
    }

    /// <summary>The skip reason Phoenix records: <c>"missing " &lt;&gt; Enum.join(fields, ", ")</c>.</summary>
    public static string SkipReason(IReadOnlyList<string> missingFields)
    {
        return "missing " + string.Join(", ", missingFields);
    }

    /// <summary>Normalizes a valid payload. <paramref name="elementIndex"/> only labels errors.</summary>
    public static NormalizedCatalogPrint Normalize(
        ProviderPayload payload,
        ReadOnlyMemory<byte> rawPayload,
        CatalogResolvedSets sets,
        int elementIndex)
    {
        ArgumentNullException.ThrowIfNull(sets);

        var context = new FieldContext(elementIndex);
        var id = context.Uuid(payload.Get("id"), "id")!.Value;
        var oracleCardId = context.Uuid(payload.Get("oracle_id"), "oracle_id")!.Value;
        var name = payload.GetString("name")!;
        var faceNames = FaceNames(payload, context);
        var setCode = CatalogText.Upcase(payload.GetString("set")!);
        var set = sets.Find(setCode);

        var isVariation = payload.IsTrue("variation");
        var variationOf = NormalizeOptionalUuid(payload.Get("variation_of"), context, "variation_of");

        return new NormalizedCatalogPrint(
            id,
            oracleCardId,
            CatalogImportConstants.Game,
            CatalogImportConstants.Provider,
            name,
            faceNames,
            setCode,
            set?.Name ?? context.TruthyString(payload, "set_name") ?? setCode,
            payload.GetString("collector_number")!,
            context.Date(payload.Get("released_at"), "released_at"),
            set?.SetType ?? context.TruthyString(payload, "set_type"),
            context.NullableString(payload.Get("layout"), "layout"),
            context.NullableString(payload.Get("rarity"), "rarity"),
            Price(payload, "usd", elementIndex),
            Price(payload, "usd_foil", elementIndex),
            Price(payload, "usd_etched", elementIndex),
            Price(payload, "eur", elementIndex),
            Price(payload, "eur_foil", elementIndex),
            Price(payload, "tix", elementIndex),
            FinishAvailable(payload, "nonfoil"),
            FinishAvailable(payload, "foil"),
            FinishAvailable(payload, "etched"),
            context.NullableString(payload.Get("scryfall_uri"), "scryfall_uri"),
            ImageUri(payload, context),
            SearchText(name, faceNames),
            set?.ParentSetCode,
            set?.IconSvgUri,
            set?.StandardReleaseRootCode,
            set?.IsStandardReleaseMember ?? false,
            isVariation,
            variationOf,
            isVariation ? variationOf ?? id : id,
            rawPayload);
    }

    /// <summary><c>search_text/2</c>: the name and face names joined by spaces, lowercased, then trimmed.</summary>
    public static string SearchText(string name, IReadOnlyList<string> faceNames)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(faceNames);

        return UnicodeWhitespace.Trim(CatalogText.Downcase(string.Join(' ', [name, .. faceNames])));
    }

    /// <summary><c>face_names/1</c>: each face's non-null <c>name</c>, without repeats, in order.</summary>
    private static List<string> FaceNames(ProviderPayload payload, FieldContext context)
    {
        if (payload.Get("card_faces") is not { ValueKind: JsonValueKind.Array } faces)
        {
            return [];
        }

        var names = new List<string>();
        foreach (var face in faces.EnumerateArray())
        {
            if (face.ValueKind != JsonValueKind.Object)
            {
                throw context.Error("card_faces", "has a face that is not an object");
            }

            if (new ProviderPayload(face).Get("name") is { } faceName &&
                context.NullableString(faceName, "card_faces.name") is { } text &&
                !names.Contains(text, StringComparer.Ordinal))
            {
                names.Add(text);
            }
        }

        return names;
    }

    /// <summary>
    /// <c>image_uri/1</c>: a top-level <c>image_uris</c> object with a <c>normal</c> key
    /// wins, even when that value is null; otherwise the first face with a truthy
    /// <c>image_uris.normal</c>.
    /// </summary>
    private static string? ImageUri(ProviderPayload payload, FieldContext context)
    {
        if (payload.Get("image_uris") is { ValueKind: JsonValueKind.Object } imageUris &&
            new ProviderPayload(imageUris).Get("normal") is { } normal)
        {
            return context.NullableString(normal, "image_uris.normal");
        }

        if (payload.Get("card_faces") is not { ValueKind: JsonValueKind.Array } faces)
        {
            return null;
        }

        foreach (var face in faces.EnumerateArray())
        {
            if (new ProviderPayload(face).GetObject("image_uris").GetTruthy("normal") is { } faceNormal)
            {
                return context.NullableString(faceNormal, "card_faces.image_uris.normal");
            }
        }

        return null;
    }

    /// <summary>
    /// <c>price_value/2</c>: <c>Map.get(payload, "prices", %{})</c>, then a null or empty
    /// value is <see langword="null"/>, and anything else is <c>Decimal.new(to_string(v))</c>.
    /// A present <c>prices</c> that is not an object raises, as <c>Map.get/2</c> did. The
    /// pricing refresh reads prices through this rule too, so the two never disagree.
    /// </summary>
    internal static decimal? Price(ProviderPayload payload, string key, int elementIndex)
    {
        var context = new FieldContext(elementIndex);
        var prices = payload.Get("prices");
        if (prices is null)
        {
            return null;
        }

        if (prices.Value.ValueKind != JsonValueKind.Object)
        {
            throw context.Error("prices", "is not an object");
        }

        var value = new ProviderPayload(prices.Value).Get(key);
        switch (value)
        {
            case null or { ValueKind: JsonValueKind.Null }:
                return null;
            case { ValueKind: JsonValueKind.String } stringValue:
                var text = stringValue.GetString()!;
                return text.Length == 0 ? null : ParseDecimal(text, context, key);
            case { ValueKind: JsonValueKind.Number } number:
                var raw = number.GetRawText();
                if (raw.AsSpan().IndexOfAny(".eE") < 0)
                {
                    return ParseDecimal(raw, context, key);
                }

                // A JSON float decodes to an Erlang float, whose to_string/1 always keeps
                // a fractional digit, so Decimal.new/1 never yields scale 0 for it.
                var shortest = number.GetDouble().ToString("R", CultureInfo.InvariantCulture);
                var parsed = ParseDecimal(shortest, context, key);
                return parsed.Scale == 0 ? parsed + 0.0m : parsed;
            default:
                throw context.Error($"prices.{key}", "is not a decimal");
        }
    }

    private static decimal ParseDecimal(string text, FieldContext context, string key)
    {
        return decimal.TryParse(
            text,
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out var price)
            ? price
            : throw context.Error($"prices.{key}", "is not a decimal");
    }

    /// <summary>
    /// <c>finish_available?/2</c>: listed in <c>finishes</c>, or else the legacy
    /// <c>nonfoil</c>, <c>foil</c>, or same-named boolean is <c>true</c>. The pricing refresh
    /// reads finish flags through this rule too.
    /// </summary>
    internal static bool FinishAvailable(ProviderPayload payload, string finish)
    {
        if (payload.Get("finishes") is { ValueKind: JsonValueKind.Array } finishes &&
            finishes.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String && item.ValueEquals(finish)))
        {
            return true;
        }

        return payload.IsTrue(finish);
    }

    /// <summary><c>normalize_optional_uuid/1</c>: null and the empty string are absent.</summary>
    private static Guid? NormalizeOptionalUuid(JsonElement? value, FieldContext context, string field)
    {
        return value is { ValueKind: JsonValueKind.String } text && text.ValueEquals(string.Empty)
            ? null
            : context.Uuid(value, field);
    }

    private readonly struct FieldContext(int elementIndex)
    {
        public CatalogSourceFormatException Error(string field, string problem)
        {
            return new CatalogSourceFormatException($"Card source element {elementIndex} field {field} {problem}.");
        }

        public Guid? Uuid(JsonElement? value, string field)
        {
            if (value is null || value.Value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            return value.Value.ValueKind == JsonValueKind.String &&
                   Guid.TryParseExact(value.Value.GetString(), "D", out var id)
                ? id
                : throw Error(field, "is not a UUID");
        }

        public string? NullableString(JsonElement value, string field)
        {
            return value.ValueKind switch
            {
                JsonValueKind.Null => null,
                JsonValueKind.String => value.GetString(),
                _ => throw Error(field, "is not a string")
            };
        }

        public string? NullableString(JsonElement? value, string field)
        {
            return value is { } present ? NullableString(present, field) : null;
        }

        /// <summary>The value for an Elixir <c>||</c> fallback: null and false fall through.</summary>
        public string? TruthyString(ProviderPayload payload, string field)
        {
            return payload.GetTruthy(field) is { } value ? NullableString(value, field) : null;
        }

        /// <summary><c>Dataset.parse_date/1</c>: a non-string raises in Phoenix.</summary>
        public DateOnly? Date(JsonElement? value, string field)
        {
            return value switch
            {
                null or { ValueKind: JsonValueKind.Null } => null,
                { ValueKind: JsonValueKind.String } text => CatalogDateTimeText.ParseDate(text.GetString()),
                _ => throw Error(field, "is not a date string")
            };
        }
    }
}
