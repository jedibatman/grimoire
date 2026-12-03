using System.Text.Json.Serialization;
using Grimoire.GameRules.Glossary;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Playtesting.Internal.Glossary;

/// <summary>
/// <c>GET /app-api/rules/mtg/mechanics</c>: every matching mechanic summary in the model's order,
/// unpaginated, and the edition and coverage it was read from (add-mechanic-glossary design
/// Decision 11). Names are snake_case, as in the catalog contract.
/// </summary>
internal sealed record GlossaryListResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<GlossaryMechanicSummary> Data,
    [property: JsonPropertyName("meta")] GlossaryListMeta Meta);

/// <summary>
/// The list's metadata. <paramref name="TotalEntries"/> counts the summaries in <c>data</c>
/// after the query and filters.
/// </summary>
internal sealed record GlossaryListMeta(
    [property: JsonPropertyName("total_entries")] int TotalEntries,
    [property: JsonPropertyName("rules")] GlossaryRulesMeta Rules,
    [property: JsonPropertyName("coverage")] GlossaryCoverageMeta Coverage);

/// <summary><c>GET /app-api/rules/mtg/mechanics/{id}</c>: one mechanic with its rules, capabilities, and example cards.</summary>
internal sealed record GlossaryDetailResponse(
    [property: JsonPropertyName("data")] GlossaryMechanicDetail Data,
    [property: JsonPropertyName("meta")] GlossaryDetailMeta Meta);

/// <summary>The list's metadata without <c>total_entries</c>.</summary>
internal sealed record GlossaryDetailMeta(
    [property: JsonPropertyName("rules")] GlossaryRulesMeta Rules,
    [property: JsonPropertyName("coverage")] GlossaryCoverageMeta Coverage);

/// <summary>
/// The rules state and the edition read. The version, date, and parser version are null when no
/// ruleset was read: <c>no_ruleset</c> and <c>unavailable</c>.
/// </summary>
internal sealed record GlossaryRulesMeta(
    [property: JsonPropertyName("state")] GlossaryRulesStateToken State,
    [property: JsonPropertyName("rules_version")] string? RulesVersion,
    [property: JsonPropertyName("effective_date")] DateOnly? EffectiveDate,
    [property: JsonPropertyName("parser_version")] string? ParserVersion);

/// <summary>Whether keyword coverage could be counted for this response.</summary>
internal sealed record GlossaryCoverageMeta(
    [property: JsonPropertyName("state")] GlossaryCoverageStateToken State);

/// <summary>One mechanic in the list. <paramref name="Match"/> is null without a query.</summary>
internal sealed record GlossaryMechanicSummary(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] GlossaryKindToken Kind,
    [property: JsonPropertyName("rule_number")] string RuleNumber,
    [property: JsonPropertyName("engine_status")] GlossaryEngineStatusToken EngineStatus,
    [property: JsonPropertyName("parser_recognition")] GlossaryParserRecognitionToken ParserRecognition,
    [property: JsonPropertyName("catalog_keywords")] IReadOnlyList<string> CatalogKeywords,
    [property: JsonPropertyName("coverage")] GlossaryCoverage? Coverage,
    [property: JsonPropertyName("match")] GlossaryMatchToken? Match);

/// <summary>One mechanic: every summary field but <c>match</c>, then its rules, capabilities, and example cards.</summary>
internal sealed record GlossaryMechanicDetail(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] GlossaryKindToken Kind,
    [property: JsonPropertyName("rule_number")] string RuleNumber,
    [property: JsonPropertyName("engine_status")] GlossaryEngineStatusToken EngineStatus,
    [property: JsonPropertyName("parser_recognition")] GlossaryParserRecognitionToken ParserRecognition,
    [property: JsonPropertyName("catalog_keywords")] IReadOnlyList<string> CatalogKeywords,
    [property: JsonPropertyName("coverage")] GlossaryCoverage? Coverage,
    [property: JsonPropertyName("rules")] IReadOnlyList<GlossaryRule> Rules,
    [property: JsonPropertyName("capabilities")] IReadOnlyList<GlossaryCapabilityPresence> Capabilities,
    [property: JsonPropertyName("examples")] GlossaryExamples Examples);

/// <summary>
/// Commander cards holding one of the mechanic's catalog keywords, and how many count as covered;
/// null while coverage is unavailable.
/// </summary>
internal sealed record GlossaryCoverage(
    [property: JsonPropertyName("covered")] int Covered,
    [property: JsonPropertyName("total")] int Total);

/// <summary>
/// One rule of a mechanic, in source order: its number, depth below the keyword rule, its text
/// with continuation lines after line feeds, and its examples. The text is stored rules text and
/// is served only here.
/// </summary>
internal sealed record GlossaryRule(
    [property: JsonPropertyName("number")] string Number,
    [property: JsonPropertyName("depth")] int Depth,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("examples")] IReadOnlyList<string> Examples);

/// <summary>One capability the mechanic needs, in taxonomy order, and whether the engine has it.</summary>
internal sealed record GlossaryCapabilityPresence(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("present")] bool Present);

/// <summary>
/// The keyword-filtered catalog browse: its state and, while available, its total and first
/// cards in browse order. <paramref name="Total"/> is null and <paramref name="Cards"/> empty
/// while the catalog is not available.
/// </summary>
internal sealed record GlossaryExamples(
    [property: JsonPropertyName("catalog_state")] GlossaryCatalogStateToken CatalogState,
    [property: JsonPropertyName("total")] int? Total,
    [property: JsonPropertyName("cards")] IReadOnlyList<GlossaryExampleCard> Cards);

/// <summary>One example card, as the catalog list shows it.</summary>
internal sealed record GlossaryExampleCard(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("type_line")] string? TypeLine,
    [property: JsonPropertyName("mana_cost")] string? ManaCost,
    [property: JsonPropertyName("thumbnail_uri")] string? ThumbnailUri);

/// <summary>A mechanic's kind on the wire; the names are <see cref="GlossaryNames"/>'s.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryKindToken>))]
internal enum GlossaryKindToken
{
    [JsonStringEnumMemberName("keyword_ability")]
    KeywordAbility,

    [JsonStringEnumMemberName("keyword_action")]
    KeywordAction
}

/// <summary>A mechanic's engine status on the wire; the names are <see cref="GlossaryNames"/>'s.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryEngineStatusToken>))]
internal enum GlossaryEngineStatusToken
{
    [JsonStringEnumMemberName("implemented")]
    Implemented,

    [JsonStringEnumMemberName("partial")]
    Partial,

    [JsonStringEnumMemberName("no_capability_needed")]
    NoCapabilityNeeded,

    [JsonStringEnumMemberName("not_implemented")]
    NotImplemented
}

/// <summary>A mechanic's parser recognition on the wire; the names are <see cref="GlossaryNames"/>'s.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryParserRecognitionToken>))]
internal enum GlossaryParserRecognitionToken
{
    [JsonStringEnumMemberName("lowerable")]
    Lowerable,

    [JsonStringEnumMemberName("recognized")]
    Recognized,

    [JsonStringEnumMemberName("catalog_only")]
    CatalogOnly
}

/// <summary>Why a mechanic matched a query, on the wire; the names are <see cref="GlossaryNames"/>'s.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryMatchToken>))]
internal enum GlossaryMatchToken
{
    [JsonStringEnumMemberName("name")]
    Name,

    [JsonStringEnumMemberName("keyword")]
    Keyword,

    [JsonStringEnumMemberName("rule_number")]
    RuleNumber,

    [JsonStringEnumMemberName("rule_text")]
    RuleText
}

/// <summary>The glossary's rules state on the wire; the names are <see cref="GlossaryNames"/>'s.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryRulesStateToken>))]
internal enum GlossaryRulesStateToken
{
    [JsonStringEnumMemberName("available")]
    Available,

    [JsonStringEnumMemberName("no_text")]
    NoText,

    [JsonStringEnumMemberName("no_ruleset")]
    NoRuleset,

    [JsonStringEnumMemberName("unavailable")]
    Unavailable
}

/// <summary>Whether keyword coverage was counted.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryCoverageStateToken>))]
internal enum GlossaryCoverageStateToken
{
    [JsonStringEnumMemberName("available")]
    Available,

    [JsonStringEnumMemberName("unavailable")]
    Unavailable
}

/// <summary>The catalog state of the example cards; the names are <see cref="CatalogStateTokens"/>'.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GlossaryCatalogStateToken>))]
internal enum GlossaryCatalogStateToken
{
    [JsonStringEnumMemberName(CatalogStateTokens.Available)]
    Available,

    [JsonStringEnumMemberName(CatalogStateTokens.Absent)]
    Absent,

    [JsonStringEnumMemberName(CatalogStateTokens.Incompatible)]
    Incompatible,

    [JsonStringEnumMemberName(CatalogStateTokens.NotReady)]
    NotReady
}

/// <summary>Builds the representations from the rules library's model and the catalog contract's answers.</summary>
internal static class GlossaryRepresentations
{
    public static GlossaryMechanicSummary Summary(Mechanic mechanic, GlossaryCoverage? coverage, MechanicMatchKind? match)
    {
        ArgumentNullException.ThrowIfNull(mechanic);
        return new GlossaryMechanicSummary(
            mechanic.Id,
            mechanic.Name,
            Token(mechanic.Kind),
            mechanic.RuleNumber,
            Token(mechanic.EngineStatus),
            Token(mechanic.ParserRecognition),
            [.. mechanic.CatalogKeywords],
            coverage,
            match is { } kind ? Token(kind) : null);
    }

    public static GlossaryMechanicDetail Detail(Mechanic mechanic, GlossaryCoverage? coverage, GlossaryExamples examples)
    {
        ArgumentNullException.ThrowIfNull(mechanic);
        ArgumentNullException.ThrowIfNull(examples);
        return new GlossaryMechanicDetail(
            mechanic.Id,
            mechanic.Name,
            Token(mechanic.Kind),
            mechanic.RuleNumber,
            Token(mechanic.EngineStatus),
            Token(mechanic.ParserRecognition),
            [.. mechanic.CatalogKeywords],
            coverage,
            [.. mechanic.Rules.Select(static rule => new GlossaryRule(rule.Number, rule.Depth, rule.Text, [.. rule.Examples]))],
            [.. mechanic.Capabilities.Select(static capability => new GlossaryCapabilityPresence(capability.Id, capability.Present))],
            examples);
    }

    /// <summary>The rules state and, when a ruleset was read, its version, date, and parser version.</summary>
    public static GlossaryRulesMeta Rules(GlossaryRulesState state, RulesetManifest? ruleset) =>
        new(Token(state), ruleset?.RulesVersion, ruleset?.EffectiveDate, ruleset?.ParserVersion);

    public static GlossaryCoverage Coverage(CatalogKeywordCoverage coverage)
    {
        ArgumentNullException.ThrowIfNull(coverage);
        return new GlossaryCoverage(coverage.Covered, coverage.Total);
    }

    /// <summary>The example cards of a keyword-filtered browse, or its catalog state with no total and no cards.</summary>
    public static GlossaryExamples Examples(CatalogKeywordCardsResult result) => result switch
    {
        CatalogKeywordCardsResult.Available available => new GlossaryExamples(
            GlossaryCatalogStateToken.Available,
            available.Total,
            [.. available.Cards.Select(static card => new GlossaryExampleCard(card.Id, card.Name, card.TypeLine, card.ManaCost, card.ThumbnailUri))]),
        CatalogKeywordCardsResult.Unavailable unavailable => new GlossaryExamples(Token(unavailable.State), null, []),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
    };

    public static GlossaryKindToken Token(MechanicKind value) => value switch
    {
        MechanicKind.KeywordAbility => GlossaryKindToken.KeywordAbility,
        MechanicKind.KeywordAction => GlossaryKindToken.KeywordAction,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static GlossaryEngineStatusToken Token(MechanicEngineStatus value) => value switch
    {
        MechanicEngineStatus.Implemented => GlossaryEngineStatusToken.Implemented,
        MechanicEngineStatus.Partial => GlossaryEngineStatusToken.Partial,
        MechanicEngineStatus.NoCapabilityNeeded => GlossaryEngineStatusToken.NoCapabilityNeeded,
        MechanicEngineStatus.NotImplemented => GlossaryEngineStatusToken.NotImplemented,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static GlossaryParserRecognitionToken Token(MechanicParserRecognition value) => value switch
    {
        MechanicParserRecognition.Lowerable => GlossaryParserRecognitionToken.Lowerable,
        MechanicParserRecognition.Recognized => GlossaryParserRecognitionToken.Recognized,
        MechanicParserRecognition.CatalogOnly => GlossaryParserRecognitionToken.CatalogOnly,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static GlossaryMatchToken Token(MechanicMatchKind value) => value switch
    {
        MechanicMatchKind.Name => GlossaryMatchToken.Name,
        MechanicMatchKind.Keyword => GlossaryMatchToken.Keyword,
        MechanicMatchKind.RuleNumber => GlossaryMatchToken.RuleNumber,
        MechanicMatchKind.RuleText => GlossaryMatchToken.RuleText,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static GlossaryRulesStateToken Token(GlossaryRulesState value) => value switch
    {
        GlossaryRulesState.Available => GlossaryRulesStateToken.Available,
        GlossaryRulesState.NoText => GlossaryRulesStateToken.NoText,
        GlossaryRulesState.NoRuleset => GlossaryRulesStateToken.NoRuleset,
        GlossaryRulesState.Unavailable => GlossaryRulesStateToken.Unavailable,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static GlossaryCatalogStateToken Token(CatalogState value) => value switch
    {
        CatalogState.Available => GlossaryCatalogStateToken.Available,
        CatalogState.Absent => GlossaryCatalogStateToken.Absent,
        CatalogState.Incompatible => GlossaryCatalogStateToken.Incompatible,
        CatalogState.NotReady => GlossaryCatalogStateToken.NotReady,
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}
