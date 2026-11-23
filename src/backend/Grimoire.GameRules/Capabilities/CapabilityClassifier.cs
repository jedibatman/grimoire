using System.Collections.Immutable;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Capabilities;

/// <summary>Detects capability requirements from a card snapshot.</summary>
public static class CapabilityClassifier
{
    /// <summary>The requirements a snapshot implies, in a fixed order.</summary>
    public static ImmutableArray<CapabilityRequirement> RequirementsFor(CatalogCardSnapshot snapshot) =>
        throw new NotImplementedException();
}
