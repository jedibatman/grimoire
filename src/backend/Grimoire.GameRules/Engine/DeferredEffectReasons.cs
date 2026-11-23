using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The closed set of reasons a capability effect is deferred instead of applied.</summary>
public static class DeferredEffectReasons
{
    /// <summary>Every reason in the set.</summary>
    public static ImmutableSortedSet<string> All => SortedKeyed.EmptySet();
}
