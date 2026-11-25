using Grimoire.GameRules.Snapshots;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>Whether a shape the playtester depends on may be read and written.</summary>
internal enum PlaytestingState
{
    /// <summary>The database marker matches and the shape row names the expected version.</summary>
    Available,

    /// <summary>The marker does not match, or the shape row is missing.</summary>
    Absent,

    /// <summary>The shape row names another version.</summary>
    Incompatible
}

/// <summary>The wire tokens of <see cref="PlaytestingState"/>.</summary>
internal static class PlaytestingStateTokens
{
    public const string Available = "available";
    public const string Absent = "absent";
    public const string Incompatible = "incompatible";

    public static string ToToken(PlaytestingState state)
    {
        return state switch
        {
            PlaytestingState.Available => Available,
            PlaytestingState.Absent => Absent,
            PlaytestingState.Incompatible => Incompatible,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null)
        };
    }
}

/// <summary>
/// The states of the three shapes playtesting writes against. Ruleset reads and writes need
/// <see cref="Rules"/>; banlist writes also need <see cref="Decks"/> (the banlist tables and
/// their grants) and <see cref="Catalog"/> (entries reference Oracle cards).
/// </summary>
/// <param name="Rules">The <c>rules</c> shape row at version 1.</param>
/// <param name="Decks">The <c>decks</c> shape row at the version the decks feature expects.</param>
/// <param name="Catalog">The <c>catalog</c> shape row at the version the catalog feature expects.</param>
internal sealed record PlaytestingAvailability(
    PlaytestingState Rules,
    PlaytestingState Decks,
    PlaytestingState Catalog)
{
    /// <summary>Whether ruleset rows may be read and written.</summary>
    public bool RulesAvailable => Rules == PlaytestingState.Available;

    /// <summary>Whether banlist rows may be written.</summary>
    public bool BanlistWritable =>
        Rules == PlaytestingState.Available &&
        Decks == PlaytestingState.Available &&
        Catalog == PlaytestingState.Available;
}

/// <summary>Reads the three shape states, without reading or writing any playtesting row.</summary>
internal interface IPlaytestingAvailabilityProbe
{
    Task<PlaytestingAvailability> ProbeAsync(CancellationToken cancellationToken);
}

/// <summary>The latest completed ruleset, or the state that prevents reading it.</summary>
internal abstract record PlaytestRulesetRead
{
    private PlaytestRulesetRead()
    {
    }

    /// <summary>
    /// The rules shape is available. <see cref="Latest"/> is the latest completed ruleset
    /// (by <c>ingested_at</c> and then <c>inserted_at</c>, both descending), or null when no
    /// completed ruleset exists.
    /// </summary>
    public sealed record Available(RulesetManifest? Latest) : PlaytestRulesetRead;

    /// <summary>The rules shape is absent or incompatible; nothing was read.</summary>
    public sealed record Unavailable(PlaytestingState State) : PlaytestRulesetRead;
}

/// <summary>Reads the latest completed ruleset as the rules library's manifest.</summary>
internal interface IPlaytestRulesetReader
{
    Task<PlaytestRulesetRead> ReadLatestCompletedAsync(CancellationToken cancellationToken);
}
