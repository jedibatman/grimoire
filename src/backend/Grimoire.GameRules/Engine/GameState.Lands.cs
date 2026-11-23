using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Land plays and entry conditions.</summary>
public sealed partial record GameState
{
    /// <summary>Plays the land <paramref name="args"/> names, with any reveal or life-payment entry choice.</summary>
    internal RulesResult<GameState> PlayLand(string playerId, RulesMap args) => throw new NotImplementedException();

    /// <summary>
    /// The entering object, tapped when it enters tapped or its entry condition is not met under
    /// <paramref name="controller"/>. No entry choice is made on this path, so a condition that needs
    /// one is not met.
    /// </summary>
    internal GameObject ApplyEntersTapped(GameObject card, PlayerState controller) => throw new NotImplementedException();
}
