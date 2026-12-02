using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

// The rules support wire representations both catalog transports serialize (report-engine-coverage
// design Decision 6). Every member names its snake_case JSON name, as the other catalog
// representations do, so the camelCase policy never applies; the type names are the OpenAPI
// schema names.

/// <summary><c>GET .../cards/{id}/rules-support</c>.</summary>
internal sealed record CatalogCardRulesSupportResponse(
    [property: JsonPropertyName("data")] CatalogCardRulesSupport Data);

/// <summary><c>GET .../rules-support/formats</c>.</summary>
internal sealed record CatalogRulesSupportFormatsResponse(
    [property: JsonPropertyName("data")] CatalogRulesSupportFormats Data);

/// <summary><c>GET .../rules-support/formats/{format}</c>.</summary>
internal sealed record CatalogRulesSupportFormatResponse(
    [property: JsonPropertyName("data")] CatalogRulesSupportFormat Data);

/// <summary><c>GET .../rules-support/formats/{format}/cards</c>: one page of a format's cards.</summary>
internal sealed record CatalogRulesSupportCardListResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<CatalogRulesSupportListedCard> Data,
    [property: JsonPropertyName("meta")] CatalogRulesSupportCardListMeta Meta);

/// <summary>
/// Where the figures come from: the support manifest's parser version and grammar digest, and the
/// catalog data date the cards were read at, with its display string in the reader's locale.
/// </summary>
internal sealed record CatalogRulesSupportProvenance(
    [property: JsonPropertyName("parser_version")] string ParserVersion,
    [property: JsonPropertyName("grammar_digest")] string GrammarDigest,
    [property: JsonPropertyName("catalog_data_as_of")] DateTimeOffset? CatalogDataAsOf,
    [property: JsonPropertyName("catalog_data_as_of_display")] string? CatalogDataAsOfDisplay);

/// <summary>A blocker as one card carries it.</summary>
/// <param name="Rules">A capability blocker's rule numbers; empty for every other kind.</param>
internal sealed record CatalogRulesSupportBlocker(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("kind")] CatalogRulesSupportBlockerKind Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("rules")] IReadOnlyList<string> Rules);

/// <summary>A blocker of a format, with the number of the format's current, not-granted legal cards that have it.</summary>
internal sealed record CatalogRulesSupportRankedBlocker(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("kind")] CatalogRulesSupportBlockerKind Kind,
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("rules")] IReadOnlyList<string> Rules,
    [property: JsonPropertyName("cards")] int Cards);

/// <summary>A code and its label: a card's catalog blocker.</summary>
internal sealed record CatalogRulesSupportCode(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label);

/// <summary>A tier reason of a current card.</summary>
internal sealed record CatalogRulesSupportTierReason(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("detail")] string? Detail);

/// <summary>A face reason of a current card; <c>excerpt</c> is the stored text its span covers, or null.</summary>
internal sealed record CatalogRulesSupportFaceReason(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("capability")] string? Capability,
    [property: JsonPropertyName("capability_label")] string? CapabilityLabel,
    [property: JsonPropertyName("detail")] string? Detail,
    [property: JsonPropertyName("start")] int? Start,
    [property: JsonPropertyName("end")] int? End,
    [property: JsonPropertyName("excerpt")] string? Excerpt);

/// <summary>One face of a current card and the reasons the manifest records on it.</summary>
internal sealed record CatalogRulesSupportFace(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("reasons")] IReadOnlyList<CatalogRulesSupportFaceReason> Reasons);

/// <summary>One card's rules support.</summary>
internal sealed record CatalogCardRulesSupport
{
    [JsonPropertyName("oracle_card_id")]
    public required Guid OracleCardId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("tier")]
    public required CatalogRulesSupportTier Tier { get; init; }

    [JsonPropertyName("assessment")]
    public required CatalogRulesSupportAssessment Assessment { get; init; }

    /// <summary>Why a not-assessed card was not assessed; null otherwise.</summary>
    [JsonPropertyName("not_assessed_reason")]
    public required CatalogRulesSupportNotAssessedReason? NotAssessedReason { get; init; }

    /// <summary>The compilation outcome; null unless the card is current.</summary>
    [JsonPropertyName("outcome")]
    public required CatalogRulesSupportOutcome? Outcome { get; init; }

    /// <summary>The card's catalog blocker, only when it is current and not granted.</summary>
    [JsonPropertyName("catalog_blocker")]
    public required CatalogRulesSupportCode? CatalogBlocker { get; init; }

    [JsonPropertyName("tier_reasons")]
    public required IReadOnlyList<CatalogRulesSupportTierReason> TierReasons { get; init; }

    [JsonPropertyName("blockers")]
    public required IReadOnlyList<CatalogRulesSupportBlocker> Blockers { get; init; }

    /// <summary>Every face of a current card; empty for a stale or not-assessed card.</summary>
    [JsonPropertyName("faces")]
    public required IReadOnlyList<CatalogRulesSupportFace> Faces { get; init; }

    [JsonPropertyName("provenance")]
    public required CatalogRulesSupportProvenance Provenance { get; init; }
}

/// <summary>
/// One format's counts. Covered, not supported, stale, and not assessed sum to the legal cards;
/// verified is a subset of covered.
/// </summary>
internal sealed record CatalogRulesSupportFormatCounts(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("legal_cards")] int LegalCards,
    [property: JsonPropertyName("covered_cards")] int CoveredCards,
    [property: JsonPropertyName("verified_cards")] int VerifiedCards,
    [property: JsonPropertyName("not_supported_cards")] int NotSupportedCards,
    [property: JsonPropertyName("stale_cards")] int StaleCards,
    [property: JsonPropertyName("not_assessed_cards")] int NotAssessedCards);

/// <summary>One format of the overview: its counts and at most five blockers of each group.</summary>
internal sealed record CatalogRulesSupportFormatSummary(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("legal_cards")] int LegalCards,
    [property: JsonPropertyName("covered_cards")] int CoveredCards,
    [property: JsonPropertyName("verified_cards")] int VerifiedCards,
    [property: JsonPropertyName("not_supported_cards")] int NotSupportedCards,
    [property: JsonPropertyName("stale_cards")] int StaleCards,
    [property: JsonPropertyName("not_assessed_cards")] int NotAssessedCards,
    [property: JsonPropertyName("top_capability_blockers")] IReadOnlyList<CatalogRulesSupportRankedBlocker> TopCapabilityBlockers,
    [property: JsonPropertyName("top_other_blockers")] IReadOnlyList<CatalogRulesSupportRankedBlocker> TopOtherBlockers);

/// <summary>Every format, in legality-list order.</summary>
internal sealed record CatalogRulesSupportFormats(
    [property: JsonPropertyName("provenance")] CatalogRulesSupportProvenance Provenance,
    [property: JsonPropertyName("formats")] IReadOnlyList<CatalogRulesSupportFormatSummary> Formats);

/// <summary>One format: its counts and both blocker groups in full, ranked.</summary>
internal sealed record CatalogRulesSupportFormat(
    [property: JsonPropertyName("provenance")] CatalogRulesSupportProvenance Provenance,
    [property: JsonPropertyName("format")] CatalogRulesSupportFormatCounts Format,
    [property: JsonPropertyName("capability_blockers")] IReadOnlyList<CatalogRulesSupportRankedBlocker> CapabilityBlockers,
    [property: JsonPropertyName("other_blockers")] IReadOnlyList<CatalogRulesSupportRankedBlocker> OtherBlockers);

/// <summary>One card of a format's card list, with its first three blockers in key order.</summary>
internal sealed record CatalogRulesSupportListedCard(
    [property: JsonPropertyName("oracle_card_id")] Guid OracleCardId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tier")] CatalogRulesSupportTier Tier,
    [property: JsonPropertyName("assessment")] CatalogRulesSupportAssessment Assessment,
    [property: JsonPropertyName("blockers")] IReadOnlyList<CatalogRulesSupportBlocker> Blockers);

/// <summary>
/// Card list pagination metadata, named as catalog search names it, without its mode, and the
/// list's provenance: the list's <c>data</c> is an array, so its provenance travels here.
/// </summary>
/// <param name="NextPage"><paramref name="Page"/> + 1 when <paramref name="HasMore"/>, otherwise <c>null</c>.</param>
internal sealed record CatalogRulesSupportCardListMeta(
    [property: JsonPropertyName("page")] int Page,
    [property: JsonPropertyName("page_size")] int PageSize,
    [property: JsonPropertyName("total_entries")] int TotalEntries,
    [property: JsonPropertyName("total_pages")] int TotalPages,
    [property: JsonPropertyName("has_more")] bool HasMore,
    [property: JsonPropertyName("next_page")] int? NextPage,
    [property: JsonPropertyName("provenance")] CatalogRulesSupportProvenance Provenance);

/// <summary>A card's effective tier.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportTier>))]
internal enum CatalogRulesSupportTier
{
    [JsonStringEnumMemberName(RulesSupportTiers.Verified)]
    Verified,

    [JsonStringEnumMemberName(RulesSupportTiers.Covered)]
    Covered,

    [JsonStringEnumMemberName(RulesSupportTiers.NotSupported)]
    NotSupported
}

/// <summary>A card's support assessment.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportAssessment>))]
internal enum CatalogRulesSupportAssessment
{
    [JsonStringEnumMemberName(RulesSupportAssessments.Current)]
    Current,

    [JsonStringEnumMemberName(RulesSupportAssessments.Stale)]
    Stale,

    [JsonStringEnumMemberName(RulesSupportAssessments.NotAssessed)]
    NotAssessed
}

/// <summary>Why a card was not assessed.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportNotAssessedReason>))]
internal enum CatalogRulesSupportNotAssessedReason
{
    [JsonStringEnumMemberName(RulesSupportNotAssessedReasons.NotCommanderLegal)]
    NotCommanderLegal,

    [JsonStringEnumMemberName(RulesSupportNotAssessedReasons.NotInSeed)]
    NotInSeed
}

/// <summary>A current card's compilation outcome.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportOutcome>))]
internal enum CatalogRulesSupportOutcome
{
    [JsonStringEnumMemberName(RulesSupportOutcomes.Complete)]
    Complete,

    [JsonStringEnumMemberName(RulesSupportOutcomes.Partial)]
    Partial,

    [JsonStringEnumMemberName(RulesSupportOutcomes.Failed)]
    Failed
}

/// <summary>A blocker's kind; <c>capability</c> ranks apart from the rest.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportBlockerKind>))]
internal enum CatalogRulesSupportBlockerKind
{
    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Capability)]
    Capability,

    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Keyword)]
    Keyword,

    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Production)]
    Production,

    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Characteristic)]
    Characteristic,

    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Catalog)]
    Catalog,

    [JsonStringEnumMemberName(RulesSupportBlockerKinds.Reason)]
    Reason
}

/// <summary>Why rules support is unavailable: the browser <c>503</c>'s <c>reason</c> and the bearer <c>errors.reason</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRulesSupportUnavailableReason>))]
internal enum CatalogRulesSupportUnavailableReason
{
    [JsonStringEnumMemberName(RulesSupportUnavailableReasons.ManifestMissing)]
    ManifestMissing,

    [JsonStringEnumMemberName(RulesSupportUnavailableReasons.ManifestMalformed)]
    ManifestMalformed,

    [JsonStringEnumMemberName(RulesSupportUnavailableReasons.ManifestVersionMismatch)]
    ManifestVersionMismatch,

    [JsonStringEnumMemberName(RulesSupportUnavailableReasons.SnapshotFailed)]
    SnapshotFailed
}
