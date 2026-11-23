using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>The setup, draw, and pass-priority legal-action families.</summary>
public static partial class RulesEngine
{
    /// <summary>
    /// The player's opening-hand actions while setup is open: bottoming owed cards, or keeping or
    /// taking a mulligan in declaration order.
    /// </summary>
    internal static ImmutableArray<GameAction> SetupActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>The draw action when the player's draw-step draw is pending; otherwise none.</summary>
    internal static ImmutableArray<GameAction> DrawActions(GameState game, string playerId) =>
        throw new NotImplementedException();

    /// <summary>The pass-priority action, with any resolution choice the top stack item asks for.</summary>
    internal static GameAction PassPriorityAction(GameState game, string playerId) =>
        throw new NotImplementedException();
}
