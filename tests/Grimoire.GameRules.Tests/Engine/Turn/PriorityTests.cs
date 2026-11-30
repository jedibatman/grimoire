using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>Priority: who may act, APNAP order, pass streaks, lost players, and the stack's last-in-first-out order.</summary>
public sealed class PriorityTests
{
    private static readonly ObjectCharacteristics Instant = new() { IsCastable = true, CardTypes = ["Instant"] };

    [Fact]
    [Rule("117.1")]
    public void PlayersWithoutPriorityCannotPassOrDraw()
    {
        var game = AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New("seed-3")));
        game = TestGames.WithZone(
            game,
            "p1",
            Zone.Hand,
            TestCards.Card("counterspell", "Counterspell", Instant with { Effects = [new CounterSpellEffect("spell")] }),
            TestCards.Card("divination", "Divination", new ObjectCharacteristics
            {
                IsCastable = true,
                CardTypes = ["Sorcery"],
                Effects = [new DrawCardsEffect(2, false, "controller", null)],
            }));

        AssertFails(RulesErrorCodes.NotPriorityPlayer, RulesEngine.ApplyAction(game, Pass("p2")));
        AssertFails(RulesErrorCodes.NotPriorityPlayer, RulesEngine.ApplyAction(game, Draw("p2")));
        Assert.Empty(RulesEngine.LegalActions(game, "p2", Viewer.Seat("p2")));
    }

    [Fact]
    [Rule("101.4")]
    [Rule("117.3b")]
    [Rule("117.3d")]
    [Rule("117.4")]
    [Rule("601.2a")]
    [Rule("405.5")]
    [Rule("608.2n")]
    public void PriorityPassesInApnapOrderAndResolveTheStackLastInFirstOut()
    {
        ImmutableArray<Seat> seats =
        [
            new() { PlayerId = "p1", Library = [TestCards.Card("opt", "Opt", Instant)], Commanders = TestCards.Cards("niv") },
            new() { PlayerId = "p2", Library = TestCards.Cards("forest"), Commanders = TestCards.Cards("tymna") },
            new() { PlayerId = "p3" },
            new() { PlayerId = "p4" },
        ];
        var game = TestGames.CompleteSetup(TestGames.New("seed-6", seats));
        Assert.Equal(["p1", "p2", "p3", "p4"], game.ApnapOrder());

        var actions = RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1"));
        Assert.Equal(2, actions.Length);
        Assert.Equal("cast_spell", actions[0].Type);
        game = TestGames.ApplyAll(game, actions[0]);
        Assert.Single(game.Stack);

        game = TestGames.ApplyAll(game, actions[1]);
        Assert.Equal("p2", game.PriorityPlayerId);
        game = TestGames.ApplyAll(game, Pass("p2"));
        Assert.Equal("p3", game.PriorityPlayerId);
        Assert.Single(game.Stack);
        game = TestGames.ApplyAll(game, Pass("p3"));
        Assert.Equal("p4", game.PriorityPlayerId);
        Assert.Single(game.Stack);
        game = TestGames.ApplyAll(game, Pass("p4"));

        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Empty(game.Stack);
        var resolved = Assert.Single(game.Players["p1"].Zones.Graveyard);
        Assert.Equal(("opt", Zone.Graveyard), (resolved.CardId, resolved.Zone));
        Assert.Equal(GameEventTypes.StackItemResolved, game.Events[^1].Type);
    }

    [Fact]
    [Rule("117.3d")]
    [Rule("117.4")]
    [Rule("704.5a")]
    [Rule("104.5")]
    public void PriorityPassesSkipLostPlayersAndOtherActionsResetThePassStreak()
    {
        var seats = TestGames.SeatsWithLibraries(["island"], ["forest", "plains", "swamp", "mountain", "island", "forest-2", "plains-2", "swamp-2"], ["swamp"], []);
        var game = TestGames.CompleteSetup(TestGames.New("seed-8", seats));

        game = TestGames.ApplyAll(game, Pass("p1"));
        Assert.Equal("p2", game.PriorityPlayerId);

        var firstCardId = game.Players["p2"].Zones.Hand[0].Id;
        game = EditZone(game, "p2", Zone.Hand, card => card.Id == firstCardId
            ? card with { Characteristics = card.Characteristics with { IsCastable = true, CardTypes = ["Instant"] } }
            : card);
        var castable = game.Players["p2"].Zones.Hand[0];
        game = TestGames.ApplyAll(game, TestGames.Action("cast:" + castable.Id, "p2", "cast_spell", RulesValue.Map([("object_id", castable.Id)])));
        Assert.Empty(game.PriorityPassPlayerIds);

        game = WithPlayer(game, "p3", static player => player with { Life = 0 }).CheckStateBasedActions();
        Assert.Equal(["p1", "p2", "p4"], game.ApnapOrder());
        Assert.Empty(RulesEngine.LegalActions(game with { PriorityPlayerId = "p3" }, "p3", Viewer.Seat("p3")));

        game = TestGames.ApplyAll(game, Pass("p2"));
        Assert.Equal("p4", game.PriorityPlayerId);
    }

    [Fact]
    [Rule("101.4")]
    [Rule("104.5")]
    [Rule("800.4j")]
    public void ApnapOrderStartsWithTheActivePlayerAndSkipsLostPlayers()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-apnap"));
        Assert.Equal(["p1", "p2", "p3", "p4"], game.ApnapOrder());
        Assert.Equal(["p3", "p4", "p1", "p2"], (game with { ActivePlayerId = "p3" }).ApnapOrder());

        var lost = game.LosePlayer("p4", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)) with { ActivePlayerId = "p3" };
        Assert.Equal(["p3", "p1", "p2"], lost.ApnapOrder());
        Assert.Equal(["p1", "p2", "p3"], (lost with { ActivePlayerId = "p4" }).ApnapOrder());
    }

    [Fact]
    [Rule("800.4a")]
    [Rule("800.4j")]
    [Rule("117.4")]
    [Rule("101.4")]
    public void PriorityAfterALostPlayerGoesToTheNextLivingSeat()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-lost-priority"));

        // The active player loses while holding priority: the seat after theirs takes it and leads APNAP.
        var activeLost = TurnTestGames.AtStep(game, TurnPhase.Main, TurnStep.PrecombatMain, "p3")
            .LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null))
            .NormalizePriorityAfterStateBasedActions();
        Assert.Equal("p4", activeLost.PriorityPlayerId);
        Assert.Equal("p4", activeLost.LivingActivePlayerId());
        Assert.Equal(["p4", "p1", "p2"], activeLost.ApnapOrder());

        activeLost = TestGames.ApplyAll(activeLost, Pass("p4"), Pass("p1"), Pass("p2"));
        Assert.Equal(TurnStep.BeginningOfCombat, activeLost.Turn.Step);
        Assert.Equal("p4", activeLost.PriorityPlayerId);

        // A non-active player loses while holding priority: the next seat takes it, keeping earlier passes.
        var priorityLost = (game with { PriorityPlayerId = "p2", PriorityPassPlayerIds = ["p1"] })
            .LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null))
            .NormalizePriorityAfterStateBasedActions();
        Assert.Equal("p3", priorityLost.PriorityPlayerId);
        Assert.Equal(["p1"], priorityLost.PriorityPassPlayerIds);
    }

    [Fact]
    [Rule("117.3d")]
    [Rule("117.4")]
    [Rule("500.2")]
    [Rule("104.5")]
    public void PassesMoveToTheNextLivingPlayerAndADrawResetsTheStreak()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-pass-streak"));

        game = TestGames.ApplyAll(game, Pass("p1"));
        Assert.Equal("p2", game.PriorityPlayerId);
        Assert.Equal(["p1"], game.PriorityPassPlayerIds);
        Assert.Equal(GameEventTypes.PriorityPassed, game.Events[^1].Type);

        game = game.LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));
        game = TestGames.ApplyAll(game, Pass("p2"));
        Assert.Equal("p4", game.PriorityPlayerId);
        Assert.Equal(["p1", "p2"], game.PriorityPassPlayerIds);

        game = TestGames.ApplyAll(game, Pass("p4"));
        Assert.Equal(TurnStep.Draw, game.Turn.Step);
        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Empty(game.PriorityPassPlayerIds);

        var drawn = TestGames.ApplyAll(game with { PriorityPassPlayerIds = ["p2"] }, Draw("p1"));
        Assert.Empty(drawn.PriorityPassPlayerIds);
        Assert.Equal("p1", drawn.PriorityPlayerId);
        Assert.Equal(["p1"], TestGames.ApplyAll(drawn, Pass("p1")).PriorityPassPlayerIds);
    }

    [Fact]
    [Rule("117.1")]
    [Rule("117.3a")]
    [Rule("104.5")]
    public void PassingRequiresPriorityALivingPlayerAClosedSetupAndNoPendingChoice()
    {
        var setup = TestGames.New("seed-pass-checks");
        AssertFails(RulesErrorCodes.SetupPhaseOpen, RulesEngine.ApplyAction(setup, Pass("p1")));

        var game = TestGames.CompleteSetup(setup);
        AssertFails(RulesErrorCodes.NotPriorityPlayer, RulesEngine.ApplyAction(game, Pass("p2")));
        AssertFails(RulesErrorCodes.UnknownPlayer, RulesEngine.ApplyAction(game with { PriorityPlayerId = "p9" }, Pass("p9")));
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(WithPlayer(game, "p1", static player => player with { HasLost = true }), Pass("p1")));
        AssertFails(
            RulesErrorCodes.CombatDeclarationPending,
            RulesEngine.ApplyAction(game with { Combat = game.Combat with { Phase = CombatPhase.DeclareAttackers } }, Pass("p1")));
        AssertFails(
            RulesErrorCodes.UnexpectedActionArgs,
            RulesEngine.ApplyAction(game, TestGames.Action("pass_priority", "p1", "pass_priority", RulesValue.Map([("target_player_id", "p2")]))));
        Assert.Empty(RulesEngine.PassPriorityAction(game, "p1").Inputs);
        Assert.Empty(RulesEngine.PassPriorityAction(game, "p1").InputKeys);
    }
}
