using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>Effect resolution, resolution-time target checks, and deferred effects.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Resolves a stack item already removed from the stack: applies or defers its effects, moves a
    /// spell's object to its destination, emits the resolution, applies the state-based actions its
    /// effects require, and puts enters-the-battlefield triggers on the stack.
    /// </summary>
    internal GameState ResolveStackItem(StackItem item) => throw new NotImplementedException();

    /// <summary>
    /// Records the resolution choice a priority pass carries (a target player or a scry decision) on
    /// the top stack item. Arguments are rejected when the top item asks for no choice. Called only
    /// with a non-empty stack; an empty-stack pass rejects arguments before reaching it.
    /// </summary>
    internal RulesResult<GameState> BindPriorityPassInputs(string playerId, RulesMap args) =>
        throw new NotImplementedException();
}
