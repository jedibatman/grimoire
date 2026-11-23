using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Capabilities;

/// <summary>The closed set of semantic capability-schema error codes.</summary>
public static class CapabilitySchemaErrorCodes
{
    /// <summary>Every code in the set.</summary>
    public static ImmutableSortedSet<string> All => SortedKeyed.EmptySet();
}
