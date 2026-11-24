using System.Text.Json;
using System.Text.Json.Serialization;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

// The catalog wire representations both transports serialize. Every member names its
// snake_case JSON name explicitly, so the global camelCase policy never applies and the generated
// schemas and the wire cannot disagree. The type names are the OpenAPI schema names.

/// <summary><c>GET .../cards</c>: one page of Oracle-card summaries.</summary>
internal sealed record CatalogSearchResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<CatalogOracleCardSummary> Data,
    [property: JsonPropertyName("meta")] CatalogSearchMeta Meta);

/// <summary>Search pagination metadata.</summary>
/// <param name="NextPage"><paramref name="Page"/> + 1 when <paramref name="HasMore"/>, otherwise <c>null</c>.</param>
internal sealed record CatalogSearchMeta(
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("page_size")] int PageSize,
    [property: JsonPropertyName("total_entries")] int TotalEntries,
    [property: JsonPropertyName("total_pages")] int TotalPages,
    [property: JsonPropertyName("has_more")] bool HasMore,
    [property: JsonPropertyName("next_page")] int? NextPage,
    [property: JsonPropertyName("mode")] CatalogSearchMode Mode);

[JsonConverter(typeof(JsonStringEnumConverter<CatalogSearchMode>))]
internal enum CatalogSearchMode
{
    [JsonStringEnumMemberName("browse")]
    Browse,

    [JsonStringEnumMemberName("search")]
    Search
}

[JsonConverter(typeof(JsonStringEnumConverter<CatalogReleaseStatus>))]
internal enum CatalogReleaseStatus
{
    [JsonStringEnumMemberName("released")]
    Released,

    [JsonStringEnumMemberName("preview")]
    Preview
}

/// <summary><c>GET .../cards/{id}</c>.</summary>
internal sealed record CatalogOracleCardDetailResponse(
    [property: JsonPropertyName("data")] CatalogOracleCardDetail Data);

/// <summary><c>GET .../cards/{id}/prints</c>.</summary>
internal sealed record CatalogGroupedPrintsResponse(
    [property: JsonPropertyName("data")] CatalogGroupedPrints Data);

/// <summary><c>GET .../prints/{id}</c>.</summary>
internal sealed record CatalogIndividualPrintResponse(
    [property: JsonPropertyName("data")] CatalogIndividualPrint Data);

/// <summary><c>GET /app-api/catalog/mtg/filter-options</c> (browser only).</summary>
internal sealed record CatalogFilterOptionsResponse(
    [property: JsonPropertyName("data")] CatalogFilterOptions Data);

/// <summary>One search result.</summary>
internal sealed record CatalogOracleCardSummary
{
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("face_names")]
    public required IReadOnlyList<string> FaceNames { get; init; }

    [JsonPropertyName("print_count")]
    public required int PrintCount { get; init; }

    [JsonPropertyName("standard_family_print_count")]
    public required int StandardFamilyPrintCount { get; init; }

    [JsonPropertyName("featured_print_id")]
    public required Guid? FeaturedPrintId { get; init; }

    [JsonPropertyName("display_print_id")]
    public required Guid? DisplayPrintId { get; init; }

    [JsonPropertyName("display_print")]
    public required CatalogPrint? DisplayPrint { get; init; }

    [JsonPropertyName("image_uri")]
    public required string? ImageUri { get; init; }

    [JsonPropertyName("thumbnail_uri")]
    public required string? ThumbnailUri { get; init; }

    [JsonPropertyName("scryfall_uri")]
    public required string? ScryfallUri { get; init; }

    [JsonPropertyName("mana_cost")]
    public required string? ManaCost { get; init; }

    [JsonPropertyName("mana_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ManaSymbols { get; init; }

    [JsonPropertyName("type_line")]
    public required string? TypeLine { get; init; }

    [JsonPropertyName("oracle_text")]
    public required string OracleText { get; init; }

    [JsonPropertyName("oracle_text_segments")]
    public required IReadOnlyList<IReadOnlyList<CatalogOracleTextSegment>> OracleTextSegments { get; init; }

    [JsonPropertyName("oracle_text_lines")]
    public required IReadOnlyList<CatalogOracleTextLine> OracleTextLines { get; init; }

    [JsonPropertyName("keywords")]
    public required IReadOnlyList<string> Keywords { get; init; }

    [JsonPropertyName("color_identity")]
    public required IReadOnlyList<string> ColorIdentity { get; init; }

    [JsonPropertyName("color_identity_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ColorIdentitySymbols { get; init; }

    [JsonPropertyName("released_at")]
    public required DateOnly? ReleasedAt { get; init; }

    [JsonPropertyName("released_at_display")]
    public required string? ReleasedAtDisplay { get; init; }

    [JsonPropertyName("is_released")]
    public required bool IsReleased { get; init; }

    [JsonPropertyName("release_status")]
    public required CatalogReleaseStatus ReleaseStatus { get; init; }

    [JsonPropertyName("face_count")]
    public required int FaceCount { get; init; }

    [JsonPropertyName("card_faces")]
    public required IReadOnlyList<CatalogCardFace> CardFaces { get; init; }
}

/// <summary>Oracle-card detail.</summary>
internal sealed record CatalogOracleCardDetail
{
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("face_names")]
    public required IReadOnlyList<string> FaceNames { get; init; }

    [JsonPropertyName("print_count")]
    public required int PrintCount { get; init; }

    [JsonPropertyName("standard_family_print_count")]
    public required int StandardFamilyPrintCount { get; init; }

    [JsonPropertyName("featured_print_id")]
    public required Guid? FeaturedPrintId { get; init; }

    [JsonPropertyName("image_uri")]
    public required string? ImageUri { get; init; }

    [JsonPropertyName("thumbnail_uri")]
    public required string? ThumbnailUri { get; init; }

    [JsonPropertyName("scryfall_uri")]
    public required string? ScryfallUri { get; init; }

    [JsonPropertyName("mana_cost")]
    public required string? ManaCost { get; init; }

    [JsonPropertyName("mana_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ManaSymbols { get; init; }

    [JsonPropertyName("type_line")]
    public required string? TypeLine { get; init; }

    [JsonPropertyName("oracle_text")]
    public required string OracleText { get; init; }

    [JsonPropertyName("oracle_text_segments")]
    public required IReadOnlyList<IReadOnlyList<CatalogOracleTextSegment>> OracleTextSegments { get; init; }

    [JsonPropertyName("oracle_text_lines")]
    public required IReadOnlyList<CatalogOracleTextLine> OracleTextLines { get; init; }

    [JsonPropertyName("keywords")]
    public required IReadOnlyList<string> Keywords { get; init; }

    [JsonPropertyName("color_identity")]
    public required IReadOnlyList<string> ColorIdentity { get; init; }

    [JsonPropertyName("color_identity_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ColorIdentitySymbols { get; init; }

    [JsonPropertyName("released_at")]
    public required DateOnly? ReleasedAt { get; init; }

    [JsonPropertyName("released_at_display")]
    public required string? ReleasedAtDisplay { get; init; }

    [JsonPropertyName("is_released")]
    public required bool IsReleased { get; init; }

    [JsonPropertyName("release_status")]
    public required CatalogReleaseStatus ReleaseStatus { get; init; }

    [JsonPropertyName("legalities")]
    public required IReadOnlyList<CatalogLegalityRow> Legalities { get; init; }

    [JsonPropertyName("face_count")]
    public required int FaceCount { get; init; }

    [JsonPropertyName("card_faces")]
    public required IReadOnlyList<CatalogCardFace> CardFaces { get; init; }

    /// <summary>The concept's stored provider JSON object, passed through unchanged.</summary>
    [JsonPropertyName("payload")]
    [RawJsonObject]
    public required JsonElement Payload { get; init; }

    /// <summary>
    /// The catalog data date: the source update instant of the latest completed import,
    /// in UTC, or <c>null</c> when that import recorded none or no import has completed.
    /// </summary>
    [JsonPropertyName("catalog_data_as_of")]
    public required DateTimeOffset? CatalogDataAsOf { get; init; }

    /// <summary><see cref="CatalogDataAsOf"/>'s UTC date in the reader's date format, or <c>null</c>.</summary>
    [JsonPropertyName("catalog_data_as_of_display")]
    public required string? CatalogDataAsOfDisplay { get; init; }
}

/// <summary>
/// The print representation. Search results, families,
/// variations, and special prints all use it; <see cref="CatalogIndividualPrint"/> adds
/// the purchase links and payload.
/// </summary>
internal record CatalogPrint
{
    [JsonPropertyName("id")]
    public required Guid Id { get; init; }

    [JsonPropertyName("oracle_card_id")]
    public required Guid OracleCardId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("face_names")]
    public required IReadOnlyList<string> FaceNames { get; init; }

    [JsonPropertyName("set_code")]
    public required string SetCode { get; init; }

    [JsonPropertyName("set_name")]
    public required string SetName { get; init; }

    [JsonPropertyName("collector_number")]
    public required string CollectorNumber { get; init; }

    [JsonPropertyName("released_at")]
    public required DateOnly? ReleasedAt { get; init; }

    [JsonPropertyName("released_at_display")]
    public required string? ReleasedAtDisplay { get; init; }

    [JsonPropertyName("set_type")]
    public required string? SetType { get; init; }

    [JsonPropertyName("parent_set_code")]
    public required string? ParentSetCode { get; init; }

    [JsonPropertyName("standard_release_root_code")]
    public required string? StandardReleaseRootCode { get; init; }

    [JsonPropertyName("type_line")]
    public required string? TypeLine { get; init; }

    [JsonPropertyName("mana_cost")]
    public required string? ManaCost { get; init; }

    [JsonPropertyName("mana_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ManaSymbols { get; init; }

    [JsonPropertyName("color_identity_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ColorIdentitySymbols { get; init; }

    [JsonPropertyName("thumbnail_uri")]
    public required string? ThumbnailUri { get; init; }

    [JsonPropertyName("layout")]
    public required string? Layout { get; init; }

    [JsonPropertyName("rarity")]
    public required string? Rarity { get; init; }

    [JsonPropertyName("prices")]
    public required CatalogPrices Prices { get; init; }

    [JsonPropertyName("prices_display")]
    public required CatalogPricesDisplay PricesDisplay { get; init; }

    [JsonPropertyName("available_finishes")]
    public required IReadOnlyList<string> AvailableFinishes { get; init; }

    /// <summary>The print's stored image link, not a payload fallback.</summary>
    [JsonPropertyName("image_uri")]
    public required string? ImageUri { get; init; }

    [JsonPropertyName("icon_svg_uri")]
    public required string? IconSvgUri { get; init; }

    [JsonPropertyName("scryfall_uri")]
    public required string? ScryfallUri { get; init; }

    [JsonPropertyName("is_released")]
    public required bool IsReleased { get; init; }

    [JsonPropertyName("release_status")]
    public required CatalogReleaseStatus ReleaseStatus { get; init; }

    [JsonPropertyName("is_standard_family_print")]
    public required bool IsStandardFamilyPrint { get; init; }

    [JsonPropertyName("is_variation")]
    public required bool IsVariation { get; init; }

    [JsonPropertyName("variation_of_print_id")]
    public required Guid? VariationOfPrintId { get; init; }

    [JsonPropertyName("variation_root_print_id")]
    public required Guid? VariationRootPrintId { get; init; }

    [JsonPropertyName("is_special_print")]
    public required bool IsSpecialPrint { get; init; }

    [JsonPropertyName("treatment_labels")]
    public required IReadOnlyList<string> TreatmentLabels { get; init; }

    [JsonPropertyName("printed_text")]
    public required string? PrintedText { get; init; }

    [JsonPropertyName("flavor_text")]
    public required string? FlavorText { get; init; }

    [JsonPropertyName("face_count")]
    public required int FaceCount { get; init; }

    [JsonPropertyName("card_faces")]
    public required IReadOnlyList<CatalogCardFace> CardFaces { get; init; }
}

/// <summary>Individual print detail.</summary>
internal sealed record CatalogIndividualPrint : CatalogPrint
{
    /// <summary>The provider's purchase links as stored; empty when none are stored.</summary>
    [JsonPropertyName("purchase_links")]
    public required IReadOnlyDictionary<string, string> PurchaseLinks { get; init; }

    /// <summary>The print's stored provider JSON object, passed through unchanged.</summary>
    [JsonPropertyName("payload")]
    [RawJsonObject]
    public required JsonElement Payload { get; init; }
}

/// <summary>
/// Raw prices: the stored decimal values, or the provider price data when none is
/// stored. Each is a decimal string that keeps its scale, or <c>null</c>.
/// </summary>
internal sealed record CatalogPrices(
    [property: JsonPropertyName("usd"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? Usd,
    [property: JsonPropertyName("usd_foil"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? UsdFoil,
    [property: JsonPropertyName("usd_etched"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? UsdEtched,
    [property: JsonPropertyName("eur"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? Eur,
    [property: JsonPropertyName("eur_foil"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? EurFoil,
    [property: JsonPropertyName("tix"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? Tix);

/// <summary>
/// The chosen currency group's localized non-null prices. Every other key, including
/// <c>tix</c>, is absent; the object is empty when no USD or EUR price exists.
/// </summary>
internal sealed record CatalogPricesDisplay(
    [property: JsonPropertyName("usd"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Usd = null,
    [property: JsonPropertyName("usd_foil"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UsdFoil = null,
    [property: JsonPropertyName("usd_etched"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? UsdEtched = null,
    [property: JsonPropertyName("eur"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Eur = null,
    [property: JsonPropertyName("eur_foil"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EurFoil = null);

/// <summary>A card face; missing face fields fall back to the card-level values.</summary>
internal sealed record CatalogCardFace
{
    [JsonPropertyName("index")]
    public required int Index { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("mana_cost")]
    public required string? ManaCost { get; init; }

    [JsonPropertyName("mana_symbols")]
    public required IReadOnlyList<CatalogSymbolToken> ManaSymbols { get; init; }

    [JsonPropertyName("type_line")]
    public required string? TypeLine { get; init; }

    [JsonPropertyName("oracle_text")]
    public required string? OracleText { get; init; }

    [JsonPropertyName("oracle_text_lines")]
    public required IReadOnlyList<CatalogOracleTextLine> OracleTextLines { get; init; }

    [JsonPropertyName("oracle_text_segments")]
    public required IReadOnlyList<IReadOnlyList<CatalogOracleTextSegment>> OracleTextSegments { get; init; }

    [JsonPropertyName("image_uri")]
    public required string? ImageUri { get; init; }

    [JsonPropertyName("modal_image_uri")]
    public required string? ModalImageUri { get; init; }

    [JsonPropertyName("thumbnail_uri")]
    public required string? ThumbnailUri { get; init; }
}

/// <summary>One Oracle-text display line. A blank line has no segments.</summary>
internal sealed record CatalogOracleTextLine(
    [property: JsonPropertyName("blank?")] bool Blank,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("segments")] IReadOnlyList<CatalogOracleTextSegment> Segments);

[JsonConverter(typeof(JsonStringEnumConverter<CatalogOracleTextSegmentKind>))]
internal enum CatalogOracleTextSegmentKind
{
    [JsonStringEnumMemberName("text")]
    Text,

    [JsonStringEnumMemberName("symbol")]
    Symbol
}

/// <summary>
/// An inline segment: <c>{"kind":"text","text":...}</c> or
/// <c>{"kind":"symbol","token":{...}}</c>. The member the other kind carries is absent,
/// so use <see cref="ForText"/> and <see cref="ForSymbol"/>.
/// </summary>
internal sealed record CatalogOracleTextSegment(
    [property: JsonPropertyName("kind")] CatalogOracleTextSegmentKind Kind,
    [property: JsonPropertyName("text"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text,
    [property: JsonPropertyName("token"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogSymbolToken? Token)
{
    public static CatalogOracleTextSegment ForText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return new CatalogOracleTextSegment(CatalogOracleTextSegmentKind.Text, text, null);
    }

    public static CatalogOracleTextSegment ForSymbol(CatalogSymbolToken token)
    {
        ArgumentNullException.ThrowIfNull(token);

        return new CatalogOracleTextSegment(CatalogOracleTextSegmentKind.Symbol, null, token);
    }
}

/// <summary>
/// A brace-delimited symbol. An unknown symbol carries only these five members: the
/// symbol, no image, its own text as the English description, mana representation, and
/// no mana value. A symbol found in the symbology copy is a
/// <see cref="CatalogKnownSymbolToken"/>, which also carries the copy's other keys,
/// each present even when <c>null</c>.
/// </summary>
[JsonDerivedType(typeof(CatalogKnownSymbolToken))]
internal record CatalogSymbolToken(
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("svg_uri")] string? SvgUri,
    [property: JsonPropertyName("english")] string? English,
    [property: JsonPropertyName("represents_mana")] bool RepresentsMana,
    [property: JsonPropertyName("cmc")] double? Cmc)
{
    /// <summary>The five-member default for a symbol the symbology copy does not know.</summary>
    public static CatalogSymbolToken Unknown(string symbol)
    {
        ArgumentNullException.ThrowIfNull(symbol);

        return new CatalogSymbolToken(symbol, null, symbol, true, null);
    }
}

/// <summary>A symbol found in the symbology copy, with every seed key the copy carries.</summary>
internal sealed record CatalogKnownSymbolToken(
    string Symbol,
    string? SvgUri,
    string? English,
    bool RepresentsMana,
    double? Cmc,
    [property: JsonPropertyName("appears_in_mana_costs")] bool? AppearsInManaCosts,
    [property: JsonPropertyName("colors")] IReadOnlyList<string>? Colors,
    [property: JsonPropertyName("funny")] bool? Funny,
    [property: JsonPropertyName("gatherer_alternates")] IReadOnlyList<string>? GathererAlternates,
    [property: JsonPropertyName("hybrid")] bool? Hybrid,
    [property: JsonPropertyName("loose_variant")] string? LooseVariant,
    [property: JsonPropertyName("mana_value")] double? ManaValue,
    [property: JsonPropertyName("object")] string? Object,
    [property: JsonPropertyName("phyrexian")] bool? Phyrexian,
    [property: JsonPropertyName("transposable")] bool? Transposable)
    : CatalogSymbolToken(Symbol, SvgUri, English, RepresentsMana, Cmc);

/// <summary>One of the thirteen legality rows.</summary>
internal sealed record CatalogLegalityRow(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("display_status")] string DisplayStatus);

/// <summary>Grouped prints.</summary>
internal sealed record CatalogGroupedPrints(
    [property: JsonPropertyName("oracle_card_id")] Guid OracleCardId,
    [property: JsonPropertyName("featured_print_id")] Guid? FeaturedPrintId,
    [property: JsonPropertyName("print_families")] IReadOnlyList<CatalogPrintFamily> PrintFamilies,
    [property: JsonPropertyName("special_prints")] IReadOnlyList<CatalogPrint> SpecialPrints);

/// <summary>A base print and its variations.</summary>
internal sealed record CatalogPrintFamily(
    [property: JsonPropertyName("root_print_id")] Guid? RootPrintId,
    [property: JsonPropertyName("base_print")] CatalogPrint BasePrint,
    [property: JsonPropertyName("variations")] IReadOnlyList<CatalogPrint> Variations);

/// <summary>
/// The browser filter options. The color toggles are fixed
/// (W, U, B, R, G, C) and are not served.
/// </summary>
internal sealed record CatalogFilterOptions(
    [property: JsonPropertyName("sets")] IReadOnlyList<CatalogSetFilterOption> Sets,
    [property: JsonPropertyName("rarities")] IReadOnlyList<string> Rarities,
    [property: JsonPropertyName("types")] IReadOnlyList<string> Types);

/// <summary>A set with metadata that has at least one local print.</summary>
internal sealed record CatalogSetFilterOption(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("icon_svg_uri")] string? IconSvgUri,
    [property: JsonPropertyName("released_at")] DateOnly? ReleasedAt);
