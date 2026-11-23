using System.Collections.Immutable;

namespace Grimoire.GameRules.Engine;

/// <summary>A seat at game creation: its player, cards by zone, and optional starting life.</summary>
public sealed record Seat
{
    /// <summary>The player identifier; seat n defaults to <c>p{n}</c>, counting from 1.</summary>
    public string? PlayerId { get; init; }

    public ImmutableArray<SeatCard> Library { get; init; } = [];

    public ImmutableArray<SeatCard> Commanders { get; init; } = [];

    public ImmutableArray<SeatCard> Battlefield { get; init; } = [];

    /// <summary>Starting life; the format's starting life when null.</summary>
    public long? Life { get; init; }
}

/// <summary>One card in a seat.</summary>
public sealed record SeatCard
{
    public required string CardId { get; init; }

    public string? Name { get; init; }

    public string? CommanderDesignationId { get; init; }

    public string? AttachedToId { get; init; }

    /// <summary>Characteristics supplied by test fixtures; the capability record fills the rest.</summary>
    public ObjectCharacteristics? Characteristics { get; internal init; }
}
