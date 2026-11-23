using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// A viewer's projection of a game. Every viewer sees the public zones, the stack, setup, combat,
/// commander bookkeeping, and the state hash; hands and libraries follow <see cref="PlayerZonesView"/>.
/// Only the omniscient viewer gets whole stack items and the latest event hash.
/// </summary>
public sealed record GameView : ICanonicalRecord
{
    internal GameView()
    {
    }

    public GameStatus Status { get; internal init; }

    public Format Format { get; internal init; } = Format.Commander;

    public string StateHash { get; internal init; } = string.Empty;

    public TurnState Turn { get; internal init; } = new();

    public string? ActivePlayerId { get; internal init; }

    public string? PriorityPlayerId { get; internal init; }

    public SetupState Setup { get; internal init; } = new();

    public CombatState Combat { get; internal init; } = new();

    public CommanderState Commander { get; internal init; } = new();

    /// <summary>The stack, top item first.</summary>
    public ImmutableArray<StackItemView> Stack { get; internal init; } = [];

    /// <summary>Players by identifier.</summary>
    public ImmutableSortedDictionary<string, PlayerView> Players { get; internal init; } = SortedKeyed.Empty<PlayerView>();

    public long EventCount { get; internal init; }

    /// <summary>
    /// The last event's hash, shown only to the omniscient viewer: event hashes cover hidden object
    /// and card identifiers, so a public or seat viewer could test guesses about hidden draws.
    /// </summary>
    public string? LatestEventHash { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("status", CanonicalNames.Of(Status))
        .Field("format", Format)
        .Field("stateHash", StateHash)
        .Field("turn", Turn)
        .Field("activePlayerId", ActivePlayerId)
        .Field("priorityPlayerId", PriorityPlayerId)
        .Field("setup", Setup)
        .Field("combat", Combat)
        .Field("commander", Commander)
        .FieldRecords("stack", Stack)
        .FieldMap("players", Players, static (inner, player) => inner.WriteRecord(player))
        .Field("eventCount", EventCount)
        .Field("latestEventHash", LatestEventHash)
        .EndObject();
}

/// <summary>A player as one viewer sees them.</summary>
public sealed record PlayerView : ICanonicalRecord
{
    internal PlayerView()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public long SeatIndex { get; internal init; }

    public long Life { get; internal init; }

    public bool HasLost { get; internal init; }

    public PlayerZonesView Zones { get; internal init; } = new();

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("seatIndex", SeatIndex)
        .Field("life", Life)
        .Field("hasLost", HasLost)
        .Field("zones", Zones)
        .EndObject();
}

/// <summary>
/// A player's zones as one viewer sees them. <see cref="Library"/> is shown only to the omniscient
/// viewer and <see cref="Hand"/> only to the player's own seat and the omniscient viewer; both counts
/// are always shown.
/// </summary>
public sealed record PlayerZonesView : ICanonicalRecord
{
    internal PlayerZonesView()
    {
    }

    public ImmutableArray<GameObject>? Library { get; internal init; }

    public long LibraryCount { get; internal init; }

    public ImmutableArray<GameObject>? Hand { get; internal init; }

    public long HandCount { get; internal init; }

    public ImmutableArray<PermanentView> Battlefield { get; internal init; } = [];

    public ImmutableArray<GameObject> Graveyard { get; internal init; } = [];

    public ImmutableArray<GameObject> Exile { get; internal init; } = [];

    public ImmutableArray<GameObject> Command { get; internal init; } = [];

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .FieldRecords("library", Library)
        .Field("libraryCount", LibraryCount)
        .FieldRecords("hand", Hand)
        .Field("handCount", HandCount)
        .FieldRecords("battlefield", Battlefield)
        .FieldRecords("graveyard", Graveyard)
        .FieldRecords("exile", Exile)
        .FieldRecords("command", Command)
        .EndObject();
}

/// <summary>
/// A battlefield object with its current characteristics. <see cref="Card"/> is the stored object,
/// whose characteristics are the printed ones; the other members apply continuous modifiers.
/// </summary>
public sealed record PermanentView : ICanonicalRecord
{
    internal PermanentView()
    {
    }

    public GameObject Card { get; internal init; } = new();

    public long? Power { get; internal init; }

    public long? Toughness { get; internal init; }

    public ImmutableArray<string> Keywords { get; internal init; } = [];

    /// <summary>True when at least one continuous modifier applies.</summary>
    public bool IsModified { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("card", Card)
        .Field("power", Power)
        .Field("toughness", Toughness)
        .Field("keywords", Keywords)
        .Field("isModified", IsModified)
        .EndObject();
}

/// <summary>
/// A stack item: its identity, its object, and its chosen targets for every viewer, and the whole
/// item, payload included, for the omniscient viewer.
/// </summary>
public sealed record StackItemView : ICanonicalRecord
{
    internal StackItemView()
    {
    }

    public string Id { get; internal init; } = string.Empty;

    public StackItemType Type { get; internal init; }

    public string ControllerId { get; internal init; } = string.Empty;

    public GameObject? Card { get; internal init; }

    public ImmutableArray<Target> Targets { get; internal init; } = [];

    /// <summary>The whole stack item, payload included; null for every viewer but the omniscient one.</summary>
    public StackItem? Item { get; internal init; }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("id", Id)
        .Field("type", CanonicalNames.Of(Type))
        .Field("controllerId", ControllerId)
        .Field("card", Card)
        .FieldRecords("targets", Targets)
        .Field("item", Item)
        .EndObject();
}
