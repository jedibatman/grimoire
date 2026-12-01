using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>The stack skeleton: what happens when every living player has passed in succession.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Completes a priority round: on an empty stack the step advances; otherwise the top item is
    /// popped and resolved with <see cref="ResolveStackItem"/>.
    /// </summary>
    internal GameState ResolvePriorityRound()
    {
        if (!Stack.IsEmpty)
        {
            return (this with { Stack = Stack.RemoveAt(0) }).ResolveStackItem(Stack[0]);
        }

        return AppendEvent(GameEventTypes.PriorityRoundCompleted, ActivePlayerId, null, null, OneEntryMap("stack_empty", true), EventCause.TurnRule(null, null))
            .AdvanceEmptyStackTurnStep();
    }
}
