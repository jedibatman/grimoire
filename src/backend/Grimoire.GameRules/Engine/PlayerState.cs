using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>A player's life, loss, and zones.</summary>
public sealed record PlayerState : ICanonicalRecord
{
    internal PlayerState()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public long SeatIndex { get; internal init; }

    public long Life { get; internal init; }

    /// <summary>The cause of the player's most recent life loss, including a life payment.</summary>
    public EventCause? LifeLossCause { get; internal init; }

    public bool HasLost { get; internal init; }

    public PlayerZones Zones { get; internal init; } = new();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("seatIndex", SeatIndex)
        .Field("life", Life)
        .Field("lifeLossCause", LifeLossCause)
        .Field("hasLost", HasLost)
        .Field("zones", Zones)
        .EndObject();
}

/// <summary>A player's zones, each in order; a library's first object is its top card.</summary>
public sealed record PlayerZones : ICanonicalRecord
{
    internal PlayerZones()
    {
    }

    public ImmutableArray<GameObject> Library { get; internal init; } = [];

    public ImmutableArray<GameObject> Hand { get; internal init; } = [];

    public ImmutableArray<GameObject> Battlefield { get; internal init; } = [];

    public ImmutableArray<GameObject> Graveyard { get; internal init; } = [];

    public ImmutableArray<GameObject> Exile { get; internal init; } = [];

    public ImmutableArray<GameObject> Command { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .FieldRecords("library", Library)
        .FieldRecords("hand", Hand)
        .FieldRecords("battlefield", Battlefield)
        .FieldRecords("graveyard", Graveyard)
        .FieldRecords("exile", Exile)
        .FieldRecords("command", Command)
        .EndObject();
}
