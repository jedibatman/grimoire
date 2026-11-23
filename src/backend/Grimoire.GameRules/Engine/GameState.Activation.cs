using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>Activated abilities and their costs, targets, and library-card choices.</summary>
public sealed partial record GameState
{
    /// <summary>Activates the ability <paramref name="args"/> names, paying its costs.</summary>
    internal RulesResult<GameState> ActivateAbility(string playerId, RulesMap args) => throw new NotImplementedException();

    /// <summary>True when a library card matches a search selector.</summary>
    internal static bool SearchSelectorMatches(GameObject card, SearchSelector selector) => throw new NotImplementedException();
}
