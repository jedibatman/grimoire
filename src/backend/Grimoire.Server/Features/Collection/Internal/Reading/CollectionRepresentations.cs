using System.Text.Json.Serialization;
using Grimoire.Server.Http;

namespace Grimoire.Server.Features.Collection.Internal.Reading;

/// <summary>The games a collection copy may belong to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionGame>))]
internal enum CollectionGame
{
    [JsonStringEnumMemberName("mtg")]
    Mtg,

    [JsonStringEnumMemberName("pokemon")]
    Pokemon,

    [JsonStringEnumMemberName("lorcana")]
    Lorcana,

    [JsonStringEnumMemberName("yugioh")]
    Yugioh,

    [JsonStringEnumMemberName("other")]
    Other
}

/// <summary>The finishes a copy may record.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionFinish>))]
internal enum CollectionFinish
{
    [JsonStringEnumMemberName("unknown")]
    Unknown,

    [JsonStringEnumMemberName("nonfoil")]
    Nonfoil,

    [JsonStringEnumMemberName("foil")]
    Foil,

    [JsonStringEnumMemberName("etched")]
    Etched
}

/// <summary>The conditions a copy may record.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionCondition>))]
internal enum CollectionCondition
{
    [JsonStringEnumMemberName("mint")]
    Mint,

    [JsonStringEnumMemberName("near_mint")]
    NearMint,

    [JsonStringEnumMemberName("light_played")]
    LightPlayed,

    [JsonStringEnumMemberName("moderately_played")]
    ModeratelyPlayed,

    [JsonStringEnumMemberName("heavily_played")]
    HeavilyPlayed,

    [JsonStringEnumMemberName("damaged")]
    Damaged
}

/// <summary>A group's valuation outcome.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionValuationStatus>))]
internal enum CollectionValuationStatus
{
    [JsonStringEnumMemberName("priced")]
    Priced,

    [JsonStringEnumMemberName("missing_finish")]
    MissingFinish,

    [JsonStringEnumMemberName("missing_price")]
    MissingPrice
}

/// <summary>The browser list orders.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionSort>))]
internal enum CollectionSort
{
    [JsonStringEnumMemberName("name_identity")]
    NameIdentity,

    [JsonStringEnumMemberName("value_desc")]
    ValueDesc
}

/// <summary>
/// The grouped collection summary both transports serialize: the
/// baseline's sixteen fields in snake_case, decimals as decimal strings, and
/// <c>quantity</c> equal to <c>copy_count</c>.
/// </summary>
internal sealed record CollectionCardSummary(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("catalog_print_id")] Guid? CatalogPrintId,
    [property: JsonPropertyName("game")] CollectionGame Game,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("set_code")] string? SetCode,
    [property: JsonPropertyName("collector_number")] string? CollectorNumber,
    [property: JsonPropertyName("copy_count")] int CopyCount,
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("finish")] CollectionFinish Finish,
    [property: JsonPropertyName("condition")] CollectionCondition Condition,
    [property: JsonPropertyName("notes")] string? Notes,
    [property: JsonPropertyName("unit_price_usd"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? UnitPriceUsd,
    [property: JsonPropertyName("unit_price_usd_display")] string? UnitPriceUsdDisplay,
    [property: JsonPropertyName("estimated_value_usd"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? EstimatedValueUsd,
    [property: JsonPropertyName("estimated_value_usd_display")] string? EstimatedValueUsdDisplay,
    [property: JsonPropertyName("valuation_status")] CollectionValuationStatus? ValuationStatus);

/// <summary><c>GET /api/v1/cards</c>: the owner's groups in the default order.</summary>
internal sealed record CollectionCardListResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<CollectionCardSummary> Data);

/// <summary>One group under <c>data</c>: the public item, create, and update answers.</summary>
internal sealed record CollectionCardResponse(
    [property: JsonPropertyName("data")] CollectionCardSummary Data);

/// <summary>
/// <c>POST /app-api/collection/cards</c>: the created group under <c>data</c>, as the public
/// create answers it; the identifiers of the copies this create inserted, lower-case and in
/// ordinal text order, so the first is the one the group answers under; and the owner's copies
/// of the group's catalog print after the create, or <c>null</c> when it has none.
/// </summary>
internal sealed record CollectionBrowserCreateResponse(
    [property: JsonPropertyName("data")] CollectionCardSummary Data,
    [property: JsonPropertyName("added_copy_ids")] IReadOnlyList<Guid> AddedCopyIds,
    [property: JsonPropertyName("print_copy_count")] int? PrintCopyCount);

/// <summary>
/// <c>POST /app-api/collection/undo-add</c>: the identifiers one add answered as
/// <c>added_copy_ids</c>, 1 to 5000 hyphenated UUIDs; duplicates count once.
/// </summary>
internal sealed record CollectionUndoAddRequest(
    [property: JsonPropertyName("copy_ids")] IReadOnlyList<string>? CopyIds);

/// <summary>
/// <c>POST /app-api/collection/undo-add</c>: the listed copies, each counted once, as removed
/// now, kept because they were edited since their insert, or missing (no copy of the caller).
/// </summary>
internal sealed record CollectionUndoAddResponse(
    [property: JsonPropertyName("removed_copies")] int RemovedCopies,
    [property: JsonPropertyName("changed_copies")] int ChangedCopies,
    [property: JsonPropertyName("missing_copies")] int MissingCopies);

/// <summary>The browser list's aggregates, with the localized total.</summary>
internal sealed record CollectionStatsRepresentation(
    [property: JsonPropertyName("total_value_usd"), JsonConverter(typeof(DecimalStringJsonConverter))] decimal? TotalValueUsd,
    [property: JsonPropertyName("total_value_usd_display")] string? TotalValueUsdDisplay,
    [property: JsonPropertyName("total_copies")] int TotalCopies,
    [property: JsonPropertyName("unique_cards")] int UniqueCards,
    [property: JsonPropertyName("different_cards")] int DifferentCards,
    [property: JsonPropertyName("priced_groups")] int PricedGroups,
    [property: JsonPropertyName("missing_finish_groups")] int MissingFinishGroups,
    [property: JsonPropertyName("missing_price_groups")] int MissingPriceGroups);

/// <summary>The pricing freshness the browser list shows.</summary>
internal sealed record CollectionPricingRepresentation(
    [property: JsonPropertyName("status")] CollectionPricingStatus Status,
    [property: JsonPropertyName("refreshed_at")] DateTimeOffset? RefreshedAt,
    [property: JsonPropertyName("refreshed_at_display")] string? RefreshedAtDisplay);

/// <summary>The pricing freshness states.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionPricingStatus>))]
internal enum CollectionPricingStatus
{
    [JsonStringEnumMemberName("fresh")]
    Fresh,

    [JsonStringEnumMemberName("stale")]
    Stale,

    [JsonStringEnumMemberName("missing")]
    Missing
}

/// <summary>The browser list's <c>meta</c>: the order, the aggregates, and pricing freshness.</summary>
internal sealed record CollectionListMeta(
    [property: JsonPropertyName("sort")] CollectionSort Sort,
    [property: JsonPropertyName("stats")] CollectionStatsRepresentation Stats,
    [property: JsonPropertyName("pricing")] CollectionPricingRepresentation Pricing);

/// <summary><c>GET /app-api/collection/cards</c>: the groups and the list <c>meta</c>.</summary>
internal sealed record CollectionBrowserListResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<CollectionCardSummary> Data,
    [property: JsonPropertyName("meta")] CollectionListMeta Meta);

/// <summary>
/// <c>GET /app-api/collection/owned-counts</c>: one entry per distinct requested Oracle card,
/// in request order.
/// </summary>
internal sealed record CollectionOwnedCountsResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<CollectionOwnedCountEntry> Data);

/// <summary>
/// The owner's copies whose catalog print belongs to one Oracle card, in any finish and
/// condition, and each such print the owner holds, sorted by the print identifier's text.
/// </summary>
internal sealed record CollectionOwnedCountEntry(
    [property: JsonPropertyName("oracle_card_id")] Guid OracleCardId,
    [property: JsonPropertyName("copies")] int Copies,
    [property: JsonPropertyName("prints")] IReadOnlyList<CollectionOwnedPrintCount> Prints);

/// <summary>The owner's copies of one print, in any finish and condition.</summary>
internal sealed record CollectionOwnedPrintCount(
    [property: JsonPropertyName("catalog_print_id")] Guid CatalogPrintId,
    [property: JsonPropertyName("copies")] int Copies);

/// <summary>
/// The referenced print's fields the browser item adds: its Oracle card, set name,
/// advertised finishes in nonfoil, foil, etched order, and the default finish.
/// </summary>
internal sealed record CollectionPrintRepresentation(
    [property: JsonPropertyName("oracle_card_id")] Guid OracleCardId,
    [property: JsonPropertyName("set_name")] string SetName,
    [property: JsonPropertyName("available_finishes")] IReadOnlyList<CollectionFinish> AvailableFinishes,
    [property: JsonPropertyName("default_finish")] CollectionFinish? DefaultFinish);

/// <summary><c>GET /app-api/collection/cards/{id}</c>: the group and its print, or <c>null</c>.</summary>
internal sealed record CollectionBrowserItemResponse(
    [property: JsonPropertyName("data")] CollectionCardSummary Data,
    [property: JsonPropertyName("print")] CollectionPrintRepresentation? Print);

/// <summary>
/// The writable members of <c>card</c> on create. <c>quantity</c> and <c>finish</c> are
/// required; the binder reads the raw object loosely (see the card input cast), so this schema
/// documents the accepted members rather than binding them.
/// </summary>
internal sealed record CollectionCardCreateFields(
    [property: JsonPropertyName("quantity")] int Quantity,
    [property: JsonPropertyName("finish")] CollectionFinish Finish)
{
    [JsonPropertyName("catalog_print_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? CatalogPrintId { get; init; }

    [JsonPropertyName("game")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionGame? Game { get; init; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    [JsonPropertyName("set_code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SetCode { get; init; }

    [JsonPropertyName("collector_number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CollectorNumber { get; init; }

    [JsonPropertyName("condition")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionCondition? Condition { get; init; }

    [JsonPropertyName("notes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; init; }
}

/// <summary>The writable members of <c>card</c> on update; every one is optional.</summary>
internal sealed record CollectionCardUpdateFields
{
    [JsonPropertyName("catalog_print_id")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? CatalogPrintId { get; init; }

    [JsonPropertyName("game")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionGame? Game { get; init; }

    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    [JsonPropertyName("set_code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SetCode { get; init; }

    [JsonPropertyName("collector_number")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CollectorNumber { get; init; }

    [JsonPropertyName("quantity")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Quantity { get; init; }

    [JsonPropertyName("finish")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionFinish? Finish { get; init; }

    [JsonPropertyName("condition")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CollectionCondition? Condition { get; init; }

    [JsonPropertyName("notes")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; init; }
}

/// <summary><c>POST</c> body: <c>{"card": {...}}</c> with the create fields.</summary>
internal sealed record CollectionCardCreateRequest(
    [property: JsonPropertyName("card")] CollectionCardCreateFields Card);

/// <summary><c>PATCH</c> and <c>PUT</c> body: <c>{"card": {...}}</c> with optional fields.</summary>
internal sealed record CollectionCardUpdateRequest(
    [property: JsonPropertyName("card")] CollectionCardUpdateFields Card);
