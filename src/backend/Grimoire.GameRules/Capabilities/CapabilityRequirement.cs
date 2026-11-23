using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// A mechanic the engine must model before a card can be supported, detected from its snapshot.
/// Requirements are inventory data; they never grant support.
/// </summary>
public sealed record CapabilityRequirement
{
    public required string Code { get; init; }

    public required string Category { get; init; }

    /// <summary><c>high</c>, <c>medium</c>, or <c>low</c>.</summary>
    public string Confidence { get; init; } = "medium";

    public string? Source { get; init; }

    public string? Text { get; init; }

    /// <summary>Diagnostic evidence, such as the matched text.</summary>
    public RulesMap Details { get; init; } = RulesValue.EmptyMap;
}
