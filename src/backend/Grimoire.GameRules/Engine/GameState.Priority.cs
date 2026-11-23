using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Priority in APNAP order, the draw step, and turn and step advancement.</summary>
public sealed partial record GameState
{
    /// <summary>Draws the active player's draw-step card.</summary>
    internal RulesResult<GameState> Draw(string playerId) => throw new NotImplementedException();

    /// <summary>
    /// Passes priority, binding any resolution choice in <paramref name="args"/>. When every living
    /// player has passed in succession, the top stack item resolves or, on an empty stack, the step
    /// advances.
    /// </summary>
    internal RulesResult<GameState> PassPriority(string playerId, RulesMap args) => throw new NotImplementedException();

    /// <summary>Living players in active-player, non-active-player order.</summary>
    internal ImmutableArray<string> ApnapOrder() => throw new NotImplementedException();

    /// <summary>True when the player is the active player and their draw-step draw has not happened.</summary>
    internal bool DrawStepPending(string playerId) => throw new NotImplementedException();
}
