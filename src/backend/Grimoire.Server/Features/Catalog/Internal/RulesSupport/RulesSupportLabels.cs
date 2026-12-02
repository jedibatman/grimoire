using System.Collections.Frozen;
using System.Globalization;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>
/// The English labels of design Decision 4: one per code in the library's published tier reason,
/// compilation reason, and capability unsupported reason sets, the characteristic-prefix labels,
/// and the blocker label forms. A unit test holds the code table total over the three sets.
/// </summary>
internal static class RulesSupportLabels
{
    private const string KeywordLabel = "Keyword the engine cannot run yet: ";
    private const string ProductionLabel = "Pattern without engine tests: ";
    private const string CharacteristicLabel = "Not modeled yet: ";

    /// <summary>Every published reason code's label.</summary>
    public static FrozenDictionary<string, string> Codes { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["not_complete"] = "The parser does not fully understand this card's text",
        ["template_untested"] = "Uses a text pattern that lacks engine tests",
        ["scenario_cost_unpayable"] = "The test game could not pay this card's cost",
        ["scenario_action_unavailable"] = "The test game could not cast or play this card",
        ["scenario_rules_error"] = "The test game hit a rules error",
        ["scenario_effect_deferred"] = "The test game deferred one of this card's effects",
        ["scenario_probe_unobserved"] = "The test game did not see this card's effect happen",
        ["scenario_nondeterministic"] = "The test game gave different results on two runs",
        ["scenario_signature_mismatch"] = "The test game saw events this card's behavior does not declare",
        ["verified_pin_mismatch"] = "This card's hand-written check no longer matches its text",
        ["unsupported_layout"] = "The parser does not handle this card layout yet",
        ["catalog_facts_insufficient"] = "The catalog lacks facts the parser needs",
        ["malformed_text"] = "The parser cannot read this card's text",
        ["unmapped_span"] = "Text the parser does not understand yet",
        ["ambiguous_production"] = "Text that matches more than one pattern",
        ["not_lowerable"] = "Recognized, but the engine cannot run it yet",
        ["characteristic_not_modeled"] = "A card characteristic the engine does not model yet",
        ["keyword_facts_mismatch"] = "The catalog's keywords disagree with the parsed text",
        ["lowering_rejected"] = "The parsed behavior failed the engine's checks",
        ["round_trip_mismatch"] = "The parsed text does not reproduce the card's wording",
        ["missing_type_line"] = "The catalog has no type line for this card",
        ["basic_land_mana_unknown"] = "The catalog does not say which mana this basic land makes",
        ["capability_not_covered"] = "The engine does not cover this card yet",
        ["capability_not_assessed"] = "This card has not been assessed",
        ["support_manifest_stale"] = "This card's text changed since support was last assessed",
        ["support_manifest_unavailable"] = "Rules support information is unavailable",
        ["capability_not_authored"] = "No engine behavior has been written for this card",
        ["invalid_capability_schema"] = "This card's engine behavior failed its schema check",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The characteristic detail prefixes' labels.</summary>
    public static FrozenDictionary<string, string> CharacteristicPrefixes { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["supertype"] = "Supertype",
        ["card_type"] = "Card type",
        ["subtype"] = "Subtype",
        ["card_shape"] = "Card shape",
        ["power_toughness"] = "Power and toughness",
        ["mana_cost"] = "Mana cost",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>The code's label, or the code itself when no label is known.</summary>
    public static string ForCode(string code) => Codes.GetValueOrDefault(code) ?? code;

    /// <summary>"Keyword the engine cannot run yet: " and the keyword in title case.</summary>
    public static string ForKeyword(string keyword) =>
        KeywordLabel + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(keyword);

    /// <summary>"Pattern without engine tests: " and the production id.</summary>
    public static string ForProduction(string production) => ProductionLabel + production;

    /// <summary>
    /// "Not modeled yet: " and the detail's prefix label, then its value when it has one, such
    /// as "Subtype Vehicle" or "Card shape"; an unknown prefix shows the raw detail.
    /// </summary>
    public static string ForCharacteristic(string detail)
    {
        var colon = detail.IndexOf(':', StringComparison.Ordinal);
        var prefix = colon < 0 ? detail : detail[..colon];
        if (!CharacteristicPrefixes.TryGetValue(prefix, out var label))
        {
            return CharacteristicLabel + detail;
        }

        return colon < 0 ? CharacteristicLabel + label : $"{CharacteristicLabel}{label} {detail[(colon + 1)..]}";
    }
}
