namespace Grimoire.GameRules.Glossary;

/// <summary>What kind of keyword rule a mechanic comes from.</summary>
public enum MechanicKind
{
    /// <summary>A keyword ability, rule <c>702.N</c> with <c>N</c> of 2 or more.</summary>
    KeywordAbility,

    /// <summary>A keyword action, rule <c>701.N</c> with <c>N</c> of 2 or more.</summary>
    KeywordAction,
}
