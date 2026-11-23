namespace Grimoire.GameRules.Engine;

/// <summary>The stack skeleton: what happens when every living player has passed in succession.</summary>
public sealed partial record GameState
{
    /// <summary>
    /// Completes a priority round: on an empty stack the step advances; otherwise the top item is
    /// popped and resolved with <see cref="ResolveStackItem"/>.
    /// </summary>
    internal GameState ResolvePriorityRound() => throw new NotImplementedException();
}
