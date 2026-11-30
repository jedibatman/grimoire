using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Support;

/// <summary>Assertions on event causes, naming every field so an unexpected one fails.</summary>
public static class CauseAssert
{
    /// <summary>Asserts the cause's kind and fields; every field not named is null, and it carries no origin.</summary>
    public static void Is(
        EventCause? cause,
        EventCauseKind kind,
        string? controllerId = null,
        string? stackItemId = null,
        string? sourceObjectId = null,
        string? sourceCardId = null,
        string? effect = null,
        long? abilityIndex = null)
    {
        Assert.NotNull(cause);
        Assert.Equal(
            (kind, controllerId, stackItemId, sourceObjectId, sourceCardId, effect, abilityIndex),
            (cause.Kind, cause.ControllerId, cause.StackItemId, cause.SourceObjectId, cause.SourceCardId, cause.Effect, cause.AbilityIndex));
        Assert.Null(cause.Origin);
    }

    /// <summary>Asserts a state-based-action cause with no other field and returns its origin, which may be null.</summary>
    public static EventCause? StateBased(EventCause? cause)
    {
        Assert.NotNull(cause);
        Assert.Equal(
            (EventCauseKind.StateBasedAction, (string?)null, (string?)null, (string?)null, (string?)null, (string?)null, (long?)null),
            (cause.Kind, cause.ControllerId, cause.StackItemId, cause.SourceObjectId, cause.SourceCardId, cause.Effect, cause.AbilityIndex));
        return cause.Origin;
    }
}
