namespace Grimoire.GameRules.Glossary;

/// <summary>The snake_case wire tokens of the glossary enums. Each switch throws on an unmapped value.</summary>
public static class GlossaryNames
{
    public static string NameOf(MechanicKind value) => value switch
    {
        MechanicKind.KeywordAbility => "keyword_ability",
        MechanicKind.KeywordAction => "keyword_action",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(MechanicEngineStatus value) => value switch
    {
        MechanicEngineStatus.Implemented => "implemented",
        MechanicEngineStatus.Partial => "partial",
        MechanicEngineStatus.NoCapabilityNeeded => "no_capability_needed",
        MechanicEngineStatus.NotImplemented => "not_implemented",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(MechanicParserRecognition value) => value switch
    {
        MechanicParserRecognition.Lowerable => "lowerable",
        MechanicParserRecognition.Recognized => "recognized",
        MechanicParserRecognition.CatalogOnly => "catalog_only",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(MechanicMatchKind value) => value switch
    {
        MechanicMatchKind.Name => "name",
        MechanicMatchKind.Keyword => "keyword",
        MechanicMatchKind.RuleNumber => "rule_number",
        MechanicMatchKind.RuleText => "rule_text",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };

    public static string NameOf(GlossaryRulesState value) => value switch
    {
        GlossaryRulesState.Available => "available",
        GlossaryRulesState.NoText => "no_text",
        GlossaryRulesState.NoRuleset => "no_ruleset",
        GlossaryRulesState.Unavailable => "unavailable",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, null),
    };
}
