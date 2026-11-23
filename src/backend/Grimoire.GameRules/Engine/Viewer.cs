namespace Grimoire.GameRules.Engine;

/// <summary>Who a projection or a legal-action query is for.</summary>
public enum ViewerKind
{
    Public,
    Seat,
    Omniscient,
}

/// <summary>
/// A redaction selector, not authentication. A seat viewer sees its own hand; a seat identifier
/// that names no seat gets the public view; the omniscient viewer is a trusted diagnostic view.
/// </summary>
public sealed record Viewer
{
    private Viewer(ViewerKind kind, string? playerId)
    {
        Kind = kind;
        PlayerId = playerId;
    }

    public ViewerKind Kind { get; }

    /// <summary>The seat's player identifier; null for the public and omniscient viewers.</summary>
    public string? PlayerId { get; }

    /// <summary>A viewer who sees only public information.</summary>
    public static Viewer Public => new(ViewerKind.Public, null);

    /// <summary>A trusted viewer who sees every zone.</summary>
    public static Viewer Omniscient => new(ViewerKind.Omniscient, null);

    /// <summary>The viewer at one seat.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="playerId"/> is null.</exception>
    public static Viewer Seat(string playerId) =>
        new(ViewerKind.Seat, playerId ?? throw new ArgumentNullException(nameof(playerId)));

    /// <summary>True when this is the seat viewer of <paramref name="playerId"/>.</summary>
    internal bool IsSeatOf(string playerId) =>
        Kind == ViewerKind.Seat && string.Equals(PlayerId, playerId, StringComparison.Ordinal);
}
