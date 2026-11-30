using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// One immutable game state. Its hash covers everything but the snapshot bundle (represented by
/// <see cref="SnapshotDigest"/>), the creation seats, and the event list (represented by its count
/// and <see cref="EventChain"/>). The hash is computed once per instance; a copy made with
/// <c>with</c> computes its own.
/// </summary>
public sealed partial record GameState : ICanonicalRecord
{
    private readonly HashMemo memo = new();

    internal GameState()
    {
    }

    private GameState(GameState original)
    {
        SnapshotBundle = original.SnapshotBundle;
        SnapshotDigest = original.SnapshotDigest;
        Format = original.Format;
        Seats = original.Seats;
        Seed = original.Seed;
        Status = original.Status;
        Turn = original.Turn;
        ActivePlayerId = original.ActivePlayerId;
        Players = original.Players;
        TurnOrder = original.TurnOrder;
        PriorityPlayerId = original.PriorityPlayerId;
        PriorityPassPlayerIds = original.PriorityPassPlayerIds;
        Stack = original.Stack;
        ManaPools = original.ManaPools;
        LandPlays = original.LandPlays;
        Setup = original.Setup;
        Combat = original.Combat;
        Commander = original.Commander;
        Events = original.Events;
        EventChain = original.EventChain;
        memo = new HashMemo();
    }

    public SnapshotBundle SnapshotBundle { get; internal init; } = new();

    /// <summary>The digest of <see cref="SnapshotBundle"/>, fixed at creation.</summary>
    public string SnapshotDigest { get; internal init; } = string.Empty;

    public Format Format { get; internal init; } = Format.Commander;

    /// <summary>The seats the game was created from.</summary>
    public ImmutableArray<Seat> Seats { get; internal init; } = [];

    public string Seed { get; internal init; } = string.Empty;

    public GameStatus Status { get; internal init; }

    public TurnState Turn { get; internal init; } = new();

    public string? ActivePlayerId { get; internal init; }

    /// <summary>Players by identifier.</summary>
    public ImmutableSortedDictionary<string, PlayerState> Players { get; internal init; } = SortedKeyed.Empty<PlayerState>();

    /// <summary>Player identifiers in seat order.</summary>
    public ImmutableArray<string> TurnOrder { get; internal init; } = [];

    public string? PriorityPlayerId { get; internal init; }

    /// <summary>
    /// The players who passed priority in succession since the last action that was not a pass, in
    /// pass order, each once. A player who loses is removed.
    /// </summary>
    public ImmutableArray<string> PriorityPassPlayerIds { get; internal init; } = [];

    /// <summary>The stack, top item first.</summary>
    public ImmutableArray<StackItem> Stack { get; internal init; } = [];

    /// <summary>Mana pools by player identifier.</summary>
    public ImmutableSortedDictionary<string, ManaPool> ManaPools { get; internal init; } = SortedKeyed.Empty<ManaPool>();

    /// <summary>Lands played this turn by player identifier.</summary>
    public ImmutableSortedDictionary<string, long> LandPlays { get; internal init; } = SortedKeyed.Empty<long>();

    public SetupState Setup { get; internal init; } = new();

    public CombatState Combat { get; internal init; } = new();

    public CommanderState Commander { get; internal init; } = new();

    /// <summary>Every event emitted so far, in order.</summary>
    public ImmutableList<GameEvent> Events { get; internal init; } = [];

    /// <summary>The event chain after the last event; 64 zeros before any event.</summary>
    public string EventChain { get; internal init; } = CanonicalHash.InitialChain;

    /// <summary>The lowercase hex hash of <c>["state", state]</c>, computed once per instance.</summary>
    public string StateHash
    {
        get
        {
            var cached = Volatile.Read(ref memo.Value);
            if (cached is not null)
            {
                return cached;
            }

            var computed = CanonicalHash.OfRecord(CanonicalHash.StateTag, this);
            return Interlocked.CompareExchange(ref memo.Value, computed, null) ?? computed;
        }
    }

    /// <summary>Returns this state with one more event, its index and the chain both advanced.</summary>
    internal GameState AppendEvent(string type, string? playerId, string? objectId, Zone? zone, RulesMap details, EventCause cause)
    {
        var gameEvent = GameEvent.Create(Events.Count, type, playerId, objectId, zone, details, cause);
        return this with
        {
            Events = Events.Add(gameEvent),
            EventChain = CanonicalHash.ExtendChain(EventChain, gameEvent.Hash),
        };
    }

    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("snapshotDigest", SnapshotDigest)
        .Field("format", Format)
        .Field("seed", Seed)
        .Field("status", CanonicalNames.Of(Status))
        .Field("turn", Turn)
        .Field("activePlayerId", ActivePlayerId)
        .FieldMap("players", Players, static (inner, player) => inner.WriteRecord(player))
        .Field("turnOrder", TurnOrder)
        .Field("priorityPlayerId", PriorityPlayerId)
        .Field("priorityPassPlayerIds", PriorityPassPlayerIds)
        .FieldRecords("stack", Stack)
        .FieldMap("manaPools", ManaPools, static (inner, pool) => inner.WriteRecord(pool))
        .Field("landPlays", LandPlays)
        .Field("setup", Setup)
        .Field("combat", Combat)
        .Field("commander", Commander)
        .Field("eventCount", Events.Count)
        .Field("eventChain", EventChain)
        .EndObject();

    /// <summary>
    /// The per-instance hash cache. It compares equal to every other cache so record equality and
    /// hashing ignore it.
    /// </summary>
    private sealed class HashMemo : IEquatable<HashMemo>
    {
        public string? Value;

        public bool Equals(HashMemo? other) => other is not null;

        public override bool Equals(object? obj) => obj is HashMemo;

        public override int GetHashCode() => 0;
    }
}
