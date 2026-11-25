using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// The rules errors the session port and the policy report for their own checks. A
/// <see cref="RulesError"/> has no public constructor, so each one comes from the engine's own
/// public boundary failing with that code: every reason stays in the library's closed code set.
/// </summary>
internal static class PlaytestRulesErrors
{
    /// <summary>An input key no legal action declares, so a bind always rejects it.</summary>
    private const string UndeclaredInputKey = "playtest_undeclared_input";

    private static readonly Lazy<GameState> EmptyTable = new(CreateEmptyTable);

    /// <summary>
    /// <c>stale_game_state</c>: a retained hash that does not match, from a bind against
    /// <paramref name="game"/> with a hash it cannot have.
    /// </summary>
    public static RulesError StaleGameState(GameState game)
    {
        ArgumentNullException.ThrowIfNull(game);
        var playerId = game.TurnOrder.IsDefaultOrEmpty ? "p1" : game.TurnOrder[0];
        return Failed(RulesEngine.BindLegalAction(game, playerId, Viewer.Seat(playerId), string.Empty, game.StateHash + "-retained", []));
    }

    /// <summary>
    /// <c>unexpected_action_args</c> for a current legal action of <paramref name="playerId"/>:
    /// the bind rejects an argument the action does not declare.
    /// </summary>
    public static RulesError UnexpectedActionArgs(GameState game, string playerId, string actionId)
    {
        ArgumentNullException.ThrowIfNull(game);
        return Failed(RulesEngine.BindLegalAction(
            game,
            playerId,
            Viewer.Seat(playerId),
            actionId,
            game.StateHash,
            [KeyValuePair.Create<string, RulesValue>(UndeclaredInputKey, RulesValue.Null)]));
    }

    /// <summary><c>illegal_action_id</c>: an empty identifier names no legal action.</summary>
    public static RulesError IllegalActionId()
    {
        var game = EmptyTable.Value;
        return Failed(RulesEngine.BindLegalAction(game, "p1", Viewer.Seat("p1"), string.Empty, game.StateHash, []));
    }

    /// <summary><c>invalid_seed</c>: a game cannot be created from an empty seed.</summary>
    public static RulesError InvalidSeed() =>
        Failed(RulesEngine.NewGame(new SnapshotBundle(), Format.Commander, [], string.Empty));

    private static RulesError Failed<T>(RulesResult<T> result) =>
        result.Error ?? throw new InvalidOperationException("The engine accepted an input it must reject.");

    /// <summary>Four empty seats: the smallest game the engine creates.</summary>
    private static GameState CreateEmptyTable()
    {
        var created = RulesEngine.NewGame(
            new SnapshotBundle(),
            Format.Commander,
            [new Seat { PlayerId = "p1" }, new Seat { PlayerId = "p2" }, new Seat { PlayerId = "p3" }, new Seat { PlayerId = "p4" }],
            "playtest-rules-errors");
        return created.IsSuccess
            ? created.Value
            : throw new InvalidOperationException("The engine refused four empty seats: " + created.Error.Code);
    }
}
