using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// A replayable trace: the game's creation inputs, the digest of the snapshot bundle it was created
/// from, and the bound actions applied to it, in order.
/// </summary>
public sealed record Replay
{
    public required Format Format { get; init; }

    public required ImmutableArray<Seat> Seats { get; init; }

    public required string Seed { get; init; }

    /// <summary>The snapshot bundle digest the trace must replay against.</summary>
    public required string SnapshotDigest { get; init; }

    public ImmutableArray<GameAction> Actions { get; init; } = [];
}
