using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// An event the engine emitted. Its hash covers every field but the hash itself, including its
/// sequence index, so equal events at different positions hash differently.
/// </summary>
public sealed record GameEvent : ICanonicalRecord
{
    internal GameEvent()
    {
    }

    /// <summary>The event's zero-based position in the game's event list.</summary>
    public long Index { get; internal init; }

    /// <summary>The snake_case event type, such as <c>card_drawn</c>.</summary>
    public string Type { get; internal init; } = string.Empty;

    public string? PlayerId { get; internal init; }

    public string? ObjectId { get; internal init; }

    public Zone? Zone { get; internal init; }

    public RulesMap Details { get; internal init; } = RulesValue.EmptyMap;

    /// <summary>What produced the event.</summary>
    public EventCause Cause { get; internal init; } = EventCause.StateBased(null);

    /// <summary>The lowercase hex hash of <c>["event", event without its hash]</c>.</summary>
    public string Hash { get; internal init; } = string.Empty;

    /// <summary>Builds an event and computes its hash.</summary>
    internal static GameEvent Create(long index, string type, string? playerId, string? objectId, Zone? zone, RulesMap details, EventCause cause)
    {
        var unhashed = new GameEvent
        {
            Index = index,
            Type = type,
            PlayerId = playerId,
            ObjectId = objectId,
            Zone = zone,
            Details = details,
            Cause = cause,
        };

        return unhashed with { Hash = CanonicalHash.Hex(CanonicalHash.Digest(CanonicalHash.EventTag, unhashed.WriteContent)) };
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer)
    {
        writer.BeginObject();
        WriteFields(writer);
        writer.Field("hash", Hash).EndObject();
    }

    private void WriteContent(CanonicalWriter writer)
    {
        writer.BeginObject();
        WriteFields(writer);
        writer.EndObject();
    }

    private void WriteFields(CanonicalWriter writer) => writer
        .Field("index", Index)
        .Field("type", Type)
        .Field("playerId", PlayerId)
        .Field("objectId", ObjectId)
        .Field("zone", CanonicalNames.Of(Zone))
        .Field("details", Details)
        .Field("cause", Cause);
}
