using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>The combat-declaration and resolution-choice legal-action families.</summary>
public static partial class RulesEngine
{
    /// <summary>
    /// The player's open combat declaration: declaring attackers, declaring blockers, or assigning
    /// combat damage once every defender has declared. Empty when none is open to the player.
    /// </summary>
    internal static ImmutableArray<GameAction> CombatDeclarationActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>
    /// The choice inputs a pass by <paramref name="playerId"/> carries for the top stack item, such
    /// as a target player or a scry decision; empty when the top item asks for none. Called only
    /// with a non-empty stack; an empty-stack pass offers no inputs without reaching it.
    /// </summary>
    internal static ImmutableArray<ActionInput> PassPriorityInputs(GameState game, string playerId) =>
        throw new NotImplementedException();
}
