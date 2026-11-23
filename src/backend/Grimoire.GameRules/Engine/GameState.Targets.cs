using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>Target requirements and the legal targets for them.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// The single-target requirement of a card's effects; null when no effect targets, and an
    /// unsupported requirement for an unknown or multiple target kinds.
    /// </summary>
    internal static TargetRequirement? TargetRequirementOf(GameObject card) => throw new NotImplementedException();

    /// <summary>The legal targets for a requirement, in a stable order; none for an unsupported requirement.</summary>
    internal ImmutableArray<Target> TargetOptions(string playerId, TargetRequirement requirement) =>
        throw new NotImplementedException();
}
