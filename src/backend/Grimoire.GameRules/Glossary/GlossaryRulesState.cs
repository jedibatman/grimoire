namespace Grimoire.GameRules.Glossary;

/// <summary>Whether the glossary has a rules edition with text to derive its mechanics from.</summary>
public enum GlossaryRulesState
{
    /// <summary>The latest completed ruleset has stored text; only this state yields mechanics.</summary>
    Available,

    /// <summary>The latest completed ruleset has no stored text.</summary>
    NoText,

    /// <summary>There is no completed ruleset.</summary>
    NoRuleset,

    /// <summary>The <c>rules</c> or <c>rules_text</c> shape is not available.</summary>
    Unavailable,
}
