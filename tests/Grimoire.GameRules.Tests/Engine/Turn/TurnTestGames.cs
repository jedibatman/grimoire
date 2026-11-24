using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>Turn-structure helpers: moving through setup and steps, editing zones, and checking failures.</summary>
internal static class TurnTestGames
{
    /// <summary>Every listed player keeps their opening hand, in order.</summary>
    public static GameState KeepHands(GameState game, params IEnumerable<string> playerIds) =>
        TestGames.ApplyAll(game, playerIds.Select(static playerId => TestGames.Action("keep_hand", playerId, "keep_hand")));

    /// <summary>From an upkeep with setup closed: passes to the draw step, draws for p1, and passes to the precombat main phase.</summary>
    public static GameState AdvanceToPrecombatMain(GameState game) =>
        TestGames.PassPriorityRound(TestGames.ApplyAll(TestGames.PassPriorityRound(game), TestGames.Action("draw", "p1", "draw")));

    /// <summary>Replaces every object in one of a player's zones.</summary>
    public static GameState EditZone(GameState game, string playerId, Zone zone, Func<GameObject, GameObject> edit)
    {
        var player = game.Players[playerId];
        ImmutableArray<GameObject> Edit(ImmutableArray<GameObject> objects) => [.. objects.Select(edit)];
        var zones = zone switch
        {
            Zone.Library => player.Zones with { Library = Edit(player.Zones.Library) },
            Zone.Hand => player.Zones with { Hand = Edit(player.Zones.Hand) },
            Zone.Battlefield => player.Zones with { Battlefield = Edit(player.Zones.Battlefield) },
            Zone.Graveyard => player.Zones with { Graveyard = Edit(player.Zones.Graveyard) },
            Zone.Exile => player.Zones with { Exile = Edit(player.Zones.Exile) },
            Zone.Command => player.Zones with { Command = Edit(player.Zones.Command) },
            _ => throw new ArgumentOutOfRangeException(nameof(zone), zone, "Objects cannot be edited in this zone."),
        };
        return game.WithPlayer(player with { Zones = zones });
    }

    /// <summary>Places test objects on a player's battlefield, then edits each by its position.</summary>
    public static GameState WithBattlefield(GameState game, string playerId, ImmutableArray<SeatCard> cards, Func<GameObject, GameObject>? edit = null)
    {
        var placed = TestGames.WithZone(game, playerId, Zone.Battlefield, cards);
        return edit is null ? placed : EditZone(placed, playerId, Zone.Battlefield, edit);
    }

    public static GameState WithPlayer(GameState game, string playerId, Func<PlayerState, PlayerState> edit) =>
        game.WithPlayer(edit(game.Players[playerId]));

    /// <summary>Moves the game to a turn step with p1 active, priority, and no passes.</summary>
    public static GameState AtStep(GameState game, TurnPhase phase, TurnStep step, string activePlayerId = "p1") => game with
    {
        Turn = new TurnState { Number = game.Turn.Number, Phase = phase, Step = step },
        ActivePlayerId = activePlayerId,
        PriorityPlayerId = activePlayerId,
        PriorityPassPlayerIds = [],
    };

    public static ImmutableArray<string> Ids(ImmutableArray<GameAction> actions) => [.. actions.Select(static action => action.Id)];

    public static ImmutableArray<string> LegalActionIds(GameState game, string playerId) =>
        Ids(RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId)));

    public static GameAction Pass(string playerId) => TestGames.Action("pass_priority", playerId, "pass_priority");

    public static GameAction Draw(string playerId) => TestGames.Action("draw", playerId, "draw");

    public static RulesResult<GameState> ApplyLegal(GameState game, string playerId, string actionId, params ImmutableArray<(string Key, RulesValue Value)> args) =>
        RulesEngine.ApplyLegalAction(
            game,
            playerId,
            Viewer.Seat(playerId),
            actionId,
            game.StateHash,
            args.Select(static arg => KeyValuePair.Create(arg.Key, arg.Value)));

    public static RulesValue TextList(params IEnumerable<string> values) => RulesValue.List(values.Select(static value => (RulesValue)value));

    /// <summary>Asserts a failure with <paramref name="code"/>, a code in the closed rules-error set.</summary>
    public static void AssertFails<T>(string code, RulesResult<T> result)
    {
        Assert.False(result.IsSuccess, $"Expected {code}.");
        Assert.Equal(code, result.Error.Code);
        Assert.Contains(result.Error.Code, RulesErrorCodes.All);
    }

    public static T AssertSuccess<T>(RulesResult<T> result)
    {
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }
}
