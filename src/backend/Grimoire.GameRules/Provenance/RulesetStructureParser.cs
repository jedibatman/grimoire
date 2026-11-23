using System.Collections.Immutable;

namespace Grimoire.GameRules.Provenance;

/// <summary>One numbered rule line: its number, place in the hierarchy, heading title, and line digest.</summary>
public sealed record RulesetRuleEntry
{
    public required string Number { get; init; }

    public string? ParentNumber { get; init; }

    /// <summary>The heading text of a top-level rule; null for every other rule.</summary>
    public string? Title { get; init; }

    public long Depth { get; init; }

    public long OrderIndex { get; init; }

    /// <summary>The lowercase hex SHA-256 of the trimmed source line.</summary>
    public required string EntryDigest { get; init; }
}

/// <summary>
/// Parses comprehensive-rules source text into rule numbering, hierarchy, headings, and line
/// digests. It never returns rule bodies.
/// </summary>
public static class RulesetStructureParser
{
    /// <summary>The parser version recorded in ruleset provenance.</summary>
    public static string Version => "structural-v1";

    /// <summary>Parses the source; returns false when it holds no rule entries.</summary>
    public static bool TryParse(string text, out ImmutableArray<RulesetRuleEntry> entries) =>
        throw new NotImplementedException();
}
