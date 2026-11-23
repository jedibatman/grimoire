using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Scenarios;

/// <summary>
/// A fixed-seed scripted game for playtesting and regression fixtures: the creation inputs, the
/// trusted actions to apply in order, and caller labels the summary echoes back.
/// </summary>
public sealed record Scenario
{
    /// <summary>The policy of a scenario whose actions are given up front.</summary>
    public const string ScriptedPolicy = "scripted";

    public required SnapshotBundle SnapshotBundle { get; init; }

    public required Format Format { get; init; }

    public required ImmutableArray<Seat> Seats { get; init; }

    public required string Seed { get; init; }

    /// <summary>The trusted actions to apply, in order.</summary>
    public ImmutableArray<GameAction> Actions { get; init; } = [];

    /// <summary>How the actions were chosen, echoed into the summary.</summary>
    public string Policy { get; init; } = ScriptedPolicy;

    /// <summary>The rules the scenario knowingly leaves unmodeled, reported in the summary.</summary>
    public ImmutableArray<string> UnsupportedRules { get; init; } = [];

    /// <summary>Caller labels, echoed unchanged into the summary.</summary>
    public RulesMap Metadata { get; init; } = RulesValue.EmptyMap;

    /// <summary>
    /// Creates the game, applies each action through the trusted path, replays the trace against
    /// the same bundle, and summarizes the result. The first creation, action, or replay failure is
    /// returned as a <see cref="ScenarioError"/>.
    /// </summary>
    public ScenarioResult Run() => Run(RulesEngine.Replay);

    /// <summary>Runs the scenario with <paramref name="replayer"/> in place of <see cref="RulesEngine.Replay"/>.</summary>
    internal ScenarioResult Run(Func<Replay, SnapshotBundle, RulesResult<GameState>> replayer)
    {
        var seats = Seats.IsDefault ? [] : Seats;
        var actions = Actions.IsDefault ? [] : Actions;
        var created = RulesEngine.NewGame(SnapshotBundle, Format, seats, Seed);
        if (!created.IsSuccess)
        {
            return ScenarioResult.Failure(new ScenarioError(ScenarioErrorCodes.GameNotCreated) { RulesError = created.Error });
        }

        var game = created.Value;
        for (var index = 0; index < actions.Length; index++)
        {
            var action = actions[index];
            var applied = action is null
                ? RulesResult.Failure<GameState>(RulesErrorCodes.InvalidTrustedInput)
                : RulesEngine.ApplyAction(game, action);
            if (!applied.IsSuccess)
            {
                return ScenarioResult.Failure(new ScenarioError(ScenarioErrorCodes.ActionFailed)
                {
                    ActionIndex = index,
                    ActionId = action?.Id,
                    RulesError = applied.Error,
                });
            }

            game = applied.Value;
        }

        var replay = RulesEngine.ReplayFromGame(created.Value, actions);
        var replayed = replayer(replay, SnapshotBundle);
        return replayed.IsSuccess
            ? ScenarioResult.Success(Summarize(seats, actions, game, replay, replayed.Value.StateHash))
            : ScenarioResult.Failure(new ScenarioError(ScenarioErrorCodes.ReplayFailed)
            {
                ActionIndex = replayed.Error.ActionIndex,
                RulesError = replayed.Error,
            });
    }

    private ScenarioSummary Summarize(
        ImmutableArray<Seat> seats,
        ImmutableArray<GameAction> actions,
        GameState game,
        Replay replay,
        string replayStateHash) => new()
        {
            Status = game.Status,
            Format = game.Format,
            Seed = game.Seed,
            Policy = Policy,
            ActionCount = actions.Length,
            EventCount = game.Events.Count,
            StateHash = game.StateHash,
            ReplayStateHash = replayStateHash,
            ReplayVerified = string.Equals(replayStateHash, game.StateHash, StringComparison.Ordinal),
            SnapshotDigest = game.SnapshotDigest,
            ReplaySnapshotDigest = replay.SnapshotDigest,
            Versions = new ScenarioVersions
            {
                Engine = SnapshotBundle.EngineVersion,
                ShuffleAlgorithm = SnapshotBundle.ShuffleAlgorithm,
                Capabilities = SnapshotBundle.Capabilities?.Version,
                Ruleset = SnapshotBundle.Ruleset?.RulesVersion,
                Banlist = SnapshotBundle.Banlist?.Version,
                Catalog = SnapshotBundle.Catalog?.Version,
            },
            Unsupported = UnsupportedOf(seats),
            Players = SortedKeyed.From(game.Players.Select(static pair => KeyValuePair.Create(pair.Key, PlayerSummaryOf(pair.Value)))),
            Metadata = Metadata,
        };

    /// <summary>
    /// The seat cards the bundle cannot play: those it marks unsupported and those it lacks. Without
    /// a capability bundle every seat card is missing.
    /// </summary>
    private ScenarioUnsupported UnsupportedOf(ImmutableArray<Seat> seats)
    {
        var seatCardIds = SortedKeyed.SetFrom(seats
            .SelectMany(static seat => seat.Library.Concat(seat.Commanders).Concat(seat.Battlefield))
            .Select(static card => card.CardId));
        var rules = UnsupportedRules.IsDefault ? [] : UnsupportedRules;
        if (SnapshotBundle.Capabilities is not { } capabilities)
        {
            return new ScenarioUnsupported
            {
                CardIds = [.. seatCardIds],
                MissingCardIds = [.. seatCardIds],
                Rules = rules,
                CatalogInsufficient = true,
            };
        }

        ImmutableArray<string> missing = [.. seatCardIds.Where(id => !capabilities.CardsByOracleId.ContainsKey(id))];
        var unsupportedIds = SortedKeyed.SetFrom(capabilities.UnsupportedCardIds.IsDefault ? [] : capabilities.UnsupportedCardIds);
        return new ScenarioUnsupported
        {
            CardIds = [.. SortedKeyed.SetFrom(seatCardIds.Where(unsupportedIds.Contains).Concat(missing))],
            MissingCardIds = missing,
            Rules = rules,
            CatalogInsufficient = missing.Length > 0,
        };
    }

    private static ScenarioPlayerSummary PlayerSummaryOf(PlayerState player) => new()
    {
        Life = player.Life,
        HasLost = player.HasLost,
        LibraryCount = player.Zones.Library.Length,
        HandCount = player.Zones.Hand.Length,
        BattlefieldCount = player.Zones.Battlefield.Length,
        GraveyardCount = player.Zones.Graveyard.Length,
        CommandCount = player.Zones.Command.Length,
    };
}
