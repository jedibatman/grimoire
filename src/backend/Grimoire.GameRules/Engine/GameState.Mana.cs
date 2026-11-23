using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Mana pools, mana abilities, color choices, and payment.</summary>
public sealed partial record GameState
{
    /// <summary>Activates the mana ability <paramref name="args"/> names, with any color choice.</summary>
    internal RulesResult<GameState> ActivateManaAbility(string playerId, RulesMap args) => throw new NotImplementedException();

    /// <summary>True when the player controls at least <paramref name="minLands"/> lands.</summary>
    internal bool ControlsMinimumLands(string playerId, long minLands) => throw new NotImplementedException();
}
