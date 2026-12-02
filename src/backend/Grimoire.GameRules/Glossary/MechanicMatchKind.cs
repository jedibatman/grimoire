namespace Grimoire.GameRules.Glossary;

/// <summary>Why a mechanic matched a search, in the order matches are ranked.</summary>
public enum MechanicMatchKind
{
    /// <summary>The query is a substring of the mechanic's name.</summary>
    Name,

    /// <summary>The query is a substring of one of the mechanic's catalog keywords.</summary>
    Keyword,

    /// <summary>The query is the mechanic's keyword rule number, an ancestor of it, or a number among its rules.</summary>
    RuleNumber,

    /// <summary>The query is a substring of a text or example among the mechanic's rules.</summary>
    RuleText,
}
