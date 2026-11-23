using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The closed set of rules error codes.</summary>
public static class RulesErrorCodes
{
    /// <summary>Every code in the set.</summary>
    public static ImmutableSortedSet<string> All => SortedKeyed.EmptySet();
}
