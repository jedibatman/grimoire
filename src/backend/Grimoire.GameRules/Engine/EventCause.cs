using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>What produced a game event.</summary>
public enum EventCauseKind
{
    Setup,
    PlayerAction,
    Cost,
    ManaAbility,
    StackItem,
    Combat,
    TurnRule,
    StateBasedAction,
}

/// <summary>
/// The cause of a game event: what produced it, who controlled that, and, for a lethal-damage
/// death, a zero-life loss, or a commander-damage loss, the recorded cause behind it. Fields that do
/// not apply to the kind are null.
/// </summary>
public sealed record EventCause : ICanonicalRecord
{
    internal EventCause()
    {
    }

    public EventCauseKind Kind { get; internal init; }

    /// <summary>The player who controlled whatever produced the event, when one did.</summary>
    public string? ControllerId { get; internal init; }

    public string? StackItemId { get; internal init; }

    public string? SourceObjectId { get; internal init; }

    public string? SourceCardId { get; internal init; }

    /// <summary>The snake_case kind of the effect that produced the event, such as <c>damage</c>.</summary>
    public string? Effect { get; internal init; }

    public long? AbilityIndex { get; internal init; }

    /// <summary>
    /// The recorded cause behind a lethal-damage death, a zero-life loss, or a commander-damage loss;
    /// an origin never carries an origin of its own.
    /// </summary>
    public EventCause? Origin { get; internal init; }

    /// <summary>Game creation, mulligans, keeping, and bottoming, with the acting player when one acts.</summary>
    internal static EventCause Setup(string? playerId) => new() { Kind = EventCauseKind.Setup, ControllerId = playerId };

    /// <summary>The direct result of an applied legal action, naming the object the action used when it has one.</summary>
    internal static EventCause PlayerAction(string playerId, GameObject? source) => new()
    {
        Kind = EventCauseKind.PlayerAction,
        ControllerId = playerId,
        SourceObjectId = source?.Id,
        SourceCardId = source?.CardId,
    };

    /// <summary>
    /// A cost paid for the object being cast, activated, or played, with the kind of a land's
    /// entry effect when the land asks for the payment. A cost is paid before any stack item exists.
    /// </summary>
    internal static EventCause Cost(string playerId, GameObject source, string? effect) => new()
    {
        Kind = EventCauseKind.Cost,
        ControllerId = playerId,
        SourceObjectId = source.Id,
        SourceCardId = source.CardId,
        Effect = effect,
    };

    /// <summary>A mana ability's production or one of its effects; it never uses the stack.</summary>
    internal static EventCause ForManaAbility(string playerId, GameObject source, long abilityIndex, string? effect) => new()
    {
        Kind = EventCauseKind.ManaAbility,
        ControllerId = playerId,
        SourceObjectId = source.Id,
        SourceCardId = source.CardId,
        Effect = effect,
        AbilityIndex = abilityIndex,
    };

    /// <summary>A resolving spell or ability, with the effect that produced the event when one did.</summary>
    internal static EventCause ForStackItem(StackItem item, string? effect) => new()
    {
        Kind = EventCauseKind.StackItem,
        ControllerId = item.ControllerId,
        StackItemId = item.Id,
        SourceObjectId = item.SourceObjectId,
        SourceCardId = item.Payload.CardId,
        Effect = effect,
        AbilityIndex = item.Type == StackItemType.Spell ? null : item.Payload.AbilityIndex,
    };

    /// <summary>The combat damage step, naming the object that dealt the damage when there is one.</summary>
    internal static EventCause Combat(GameObject? source) => new()
    {
        Kind = EventCauseKind.Combat,
        ControllerId = source?.ControllerId,
        SourceObjectId = source?.Id,
        SourceCardId = source?.CardId,
    };

    /// <summary>A turn-based rule, naming the permanent and effect kind when a static effect produced the event.</summary>
    internal static EventCause TurnRule(GameObject? source, string? effect) => new()
    {
        Kind = EventCauseKind.TurnRule,
        ControllerId = source?.ControllerId,
        SourceObjectId = source?.Id,
        SourceCardId = source?.CardId,
        Effect = effect,
    };

    /// <summary>A state-based check or an action it applies, with the origin of a death or loss without its own origin.</summary>
    internal static EventCause StateBased(EventCause? origin) => new()
    {
        Kind = EventCauseKind.StateBasedAction,
        Origin = origin is null ? null : origin with { Origin = null },
    };

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("kind", CanonicalNames.Of(Kind))
        .Field("controllerId", ControllerId)
        .Field("stackItemId", StackItemId)
        .Field("sourceObjectId", SourceObjectId)
        .Field("sourceCardId", SourceCardId)
        .Field("effect", Effect)
        .Field("abilityIndex", AbilityIndex)
        .Field("origin", Origin)
        .EndObject();
}
