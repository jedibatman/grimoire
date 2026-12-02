namespace Grimoire.Server.Features.Decks.Contracts;

/// <summary>
/// Identifies the decks feature's explicit public composition boundary. Decks publishes
/// four contracts for other features: <see cref="IDeckConstructionReader"/>,
/// <see cref="IDeckCommanderValidation"/>, <see cref="IDeckCommanderBanlistReader"/>, and
/// <see cref="ICardCapabilitySupport"/>, with the records they return. No other feature reads
/// the deck tables.
/// </summary>
public static class DecksFeature;

/// <summary>
/// Whether deck reads and writes may run. Decks is available only when the database
/// marker matches this server and database, the <c>decks</c> shape row names the current
/// manifest, and the <c>catalog</c> shape row names the catalog manifest this build
/// expects. Catalog import readiness does not gate it, and it is not an input to the
/// application readiness gate.
/// </summary>
public enum DecksState
{
    Available,
    Absent,
    Incompatible
}

public static class DecksStateTokens
{
    public const string Available = "available";
    public const string Absent = "absent";
    public const string Incompatible = "incompatible";

    public static string ToToken(DecksState state)
    {
        return state switch
        {
            DecksState.Available => Available,
            DecksState.Absent => Absent,
            DecksState.Incompatible => Incompatible,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
    }
}

/// <summary>
/// The answer of every published Decks contract that reads the deck tables: the value, or
/// the deck-unavailable result when the deck gate fails, in which case nothing was read.
/// </summary>
/// <typeparam name="T">The value the contract reads.</typeparam>
public abstract record DecksResult<T>
{
    private DecksResult()
    {
    }

    /// <summary>The deck gate passed and the contract read <see cref="Value"/>.</summary>
    public sealed record Available(T Value) : DecksResult<T>;

    /// <summary>The deck gate failed; <see cref="State"/> is absent or incompatible.</summary>
    public sealed record Unavailable(DecksState State) : DecksResult<T>;
}
