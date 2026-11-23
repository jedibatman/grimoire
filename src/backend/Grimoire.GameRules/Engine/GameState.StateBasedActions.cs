using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The state-based-action framework: lethal damage, zero toughness, zero life, and game end.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Applies state-based actions: creature deaths, attachment detaching before and after player
    /// losses, zero-life losses, game end, and priority normalization. A commander that would die
    /// returns <c>commander_replacement_required</c> with its designation identifier.
    /// </summary>
    internal RulesResult<GameState> CheckStateBasedActions() => throw new NotImplementedException();

    /// <summary>Moves lethally damaged and zero-toughness creatures to their owners' graveyards.</summary>
    internal RulesResult<GameState> DestroyLethallyDamagedCreatures() => throw new NotImplementedException();

    /// <summary>
    /// Marks a player as lost, removes their objects, stack items, and combat assignments, and emits
    /// the loss with <paramref name="lossType"/> and <paramref name="details"/>. A player who already
    /// lost is unchanged.
    /// </summary>
    internal GameState LosePlayer(string playerId, string lossType, RulesMap details) => throw new NotImplementedException();

    /// <summary>Finishes the game when at most one player has not lost.</summary>
    internal GameState FinishIfDecided() => throw new NotImplementedException();
}
