using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>The draw step, turn and step advancement, untapping, and mana pools emptying between steps.</summary>
public sealed class TurnTests
{
    private static readonly ImmutableArray<string> EightCards = ["island", "plains", "swamp", "forest", "mountain", "wastes", "tower", "sol-ring"];

    [Fact]
    [Rule("504.1")]
    [Rule("121.1")]
    [Rule("401.2")]
    [Rule("103.8c")]
    public void DrawTakesTheDrawStepCardAndReplaysToTheSameState()
    {
        var bundle = TestGames.Bundle;
        var game = TestGames.New("seed-2");
        var draw = Draw("p1");
        AssertFails(RulesErrorCodes.SetupPhaseOpen, RulesEngine.ApplyAction(game, draw));

        ImmutableArray<GameAction> setupActions = [.. game.TurnOrder.Select(static id => TestGames.Action("keep_hand", id, "keep_hand"))];
        game = TestGames.ApplyAll(game, setupActions);
        AssertFails(RulesErrorCodes.NotDrawStep, RulesEngine.ApplyAction(game, draw));

        ImmutableArray<GameAction> upkeepPasses = [.. game.ApnapOrder().Select(Pass)];
        game = TestGames.ApplyAll(game, upkeepPasses);

        var drawn = AssertSuccess(RulesEngine.ApplyAction(game, draw));
        Assert.Equal(8, drawn.Players["p1"].Zones.Hand.Length);
        Assert.Equal(2, drawn.Players["p1"].Zones.Library.Length);
        var ownView = RulesEngine.View(drawn, Viewer.Seat("p1")).Players["p1"].Zones;
        Assert.Equal(8, ownView.Hand?.Length);
        Assert.Null(ownView.Library);
        Assert.NotEqual(game.StateHash, drawn.StateHash);
        Assert.Equal(GameEventTypes.CardDrawn, drawn.Events[^1].Type);
        Assert.Matches("^[0-9a-f]{64}$", drawn.Events[^1].Hash);

        var replay = RulesEngine.ReplayFromGame(game, [.. setupActions, .. upkeepPasses, draw]);
        var replayed = AssertSuccess(RulesEngine.Replay(replay, bundle));
        Assert.Equal(drawn.Players["p1"].Zones.Hand, replayed.Players["p1"].Zones.Hand);
        Assert.Equal(drawn.StateHash, replayed.StateHash);
        Assert.Equal(drawn.Events.Select(static e => e.Hash), replayed.Events.Select(static e => e.Hash));

        AssertFails(RulesErrorCodes.SnapshotDigestMismatch, RulesEngine.Replay(replay with { SnapshotDigest = new string('0', 64) }, bundle));
    }

    [Fact]
    [Rule("903.7")]
    [Rule("103.4c")]
    public void CommanderGamesStartAtFortyLifeWithStableActionOrdering()
    {
        var game = TestGames.New("seed-4", TestGames.SeatsWithLibraries(EightCards, [], [], []));

        Assert.Equal(40, game.Players["p1"].Life);
        Assert.Equal(["keep_hand", "mulligan"], LegalActionIds(game, "p1"));

        game = TestGames.CompleteSetup(game);
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));
        game = TestGames.PassPriorityRound(game);
        Assert.Equal(["draw"], LegalActionIds(game, "p1"));
        game = TestGames.ApplyAll(game, Draw("p1"));
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("500.2")]
    [Rule("504.1")]
    [Rule("508.1")]
    public void EmptyStackPriorityAdvancesThroughTheDrawStepIntoTheNextTurn()
    {
        var seats = TestGames.SeatsWithLibraries(EightCards, ["forest", "plains", "swamp", "mountain", "island", "forest-2", "plains-2", "swamp-2"], [], []);
        var game = TestGames.CompleteSetup(TestGames.New("seed-turn", seats));

        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Beginning, Step = TurnStep.Draw }, game.Turn);
        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Equal(["draw"], LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.DrawStepPending, RulesEngine.ApplyAction(game, Pass("p1")));

        game = TestGames.ApplyAll(game, Draw("p1"));
        Assert.True(game.Turn.DrawStepDrawn);
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Main, Step = TurnStep.PrecombatMain }, game.Turn);
        Assert.Equal("p1", game.PriorityPlayerId);

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Combat, Step = TurnStep.BeginningOfCombat }, game.Turn);

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(CombatPhase.DeclareAttackers, game.Combat.Phase);
        AssertFails(RulesErrorCodes.CombatDeclarationPending, RulesEngine.ApplyAction(game, Pass("p1")));

        game = AssertSuccess(game.DeclareAttackers("p1", RulesValue.List([])));
        game = AssertSuccess(game.AssignCombatDamage());
        game = TestGames.PassPriorityRound(TestGames.PassPriorityRound(TestGames.PassPriorityRound(game)));

        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal("p2", game.ActivePlayerId);
        Assert.Equal("p2", game.PriorityPlayerId);
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p2"));
    }

    [Fact]
    [Rule("500.2")]
    [Rule("504.1")]
    [Rule("800.4k")]
    public void EachEmptyStackRoundMovesToTheNextStepAndTheLastStartsTheNextLivingPlayersTurn()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-steps"));

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Beginning, Step = TurnStep.Draw }, game.Turn);
        Assert.True(game.DrawStepPending("p1"));
        Assert.False(game.DrawStepPending("p2"));
        Assert.Equal(["draw"], RulesEngine.DrawActions(game, "p1").Select(static action => action.Id));
        Assert.Empty(RulesEngine.DrawActions(game, "p2"));
        AssertFails(RulesErrorCodes.DrawStepPending, RulesEngine.ApplyAction(game, Pass("p1")));

        game = TestGames.ApplyAll(game, Draw("p1"));
        Assert.True(game.Turn.DrawStepDrawn);
        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Empty(RulesEngine.DrawActions(game, "p1"));
        AssertFails(RulesErrorCodes.NotDrawStep, RulesEngine.ApplyAction(game, Draw("p1")));

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Main, Step = TurnStep.PrecombatMain }, game.Turn);
        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Combat, Step = TurnStep.BeginningOfCombat }, game.Turn);

        // Combat already happened this turn, so the round moves on to the postcombat main phase.
        game = TestGames.PassPriorityRound(game with { Combat = game.Combat with { Phase = CombatPhase.Complete } });
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Main, Step = TurnStep.PostcombatMain }, game.Turn);
        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Ending, Step = TurnStep.EndStep }, game.Turn);

        game = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));
        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal("p3", game.ActivePlayerId);
        Assert.Equal("p3", game.PriorityPlayerId);
        Assert.Empty(game.PriorityPassPlayerIds);
        Assert.Equal(CombatPhase.None, game.Combat.Phase);

        var advanced = game.Events.Last(static e => e.Type == GameEventTypes.TurnStepAdvanced);
        Assert.Equal(
            RulesValue.Map(
            [
                ("from", RulesValue.Map([("number", 1L), ("phase", "ending"), ("step", "end_step")])),
                ("to", RulesValue.Map([("number", 2L), ("phase", "beginning"), ("step", "upkeep")])),
                ("active_player_id", "p3"),
            ]),
            advanced.Details);
        Assert.Equal(GameEventTypes.PriorityRoundCompleted, game.Events.Last(static e => e.Type != GameEventTypes.TurnStepAdvanced).Type);
    }

    [Fact]
    [Rule("121.4")]
    [Rule("704.5b")]
    [Rule("117.5")]
    public void ADrawFromAnEmptyLibraryCountsAsTheDrawAndLosesBeforeAnyoneGetsPriority()
    {
        var game = TestGames.PassPriorityRound(TestGames.CompleteSetup(TestGames.New("seed-empty-draw")));
        game = TestGames.WithZone(game, "p1", Zone.Library);
        var handSize = game.Players["p1"].Zones.Hand.Length;

        // The draw transition counts the draw and records the player for the next check.
        var recorded = AssertSuccess(game.Draw("p1"));
        Assert.True(recorded.Turn.DrawStepDrawn);
        Assert.Equal(["p1"], recorded.Turn.EmptyLibraryDrawPlayerIds);
        Assert.Equal(handSize, recorded.Players["p1"].Zones.Hand.Length);
        Assert.False(recorded.Players["p1"].HasLost);
        Assert.Empty(RulesEngine.DrawActions(recorded, "p1"));

        // Applied as an action, the check runs before priority returns, still in the draw step.
        var eventCount = game.Events.Count;
        game = AssertSuccess(RulesEngine.ApplyAction(game, Draw("p1")));

        Assert.True(game.Players["p1"].HasLost);
        Assert.Empty(game.Turn.EmptyLibraryDrawPlayerIds);
        Assert.Equal((1L, TurnPhase.Beginning, TurnStep.Draw), (game.Turn.Number, game.Turn.Phase, game.Turn.Step));
        Assert.Equal("p2", game.PriorityPlayerId);
        Assert.Equal(
            [GameEventTypes.EmptyLibraryDraw, GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        var attempt = game.Events[eventCount];
        Assert.Equal(("p1", Zone.Library), (attempt.PlayerId, attempt.Zone));
        var loss = game.Events[eventCount + 1];
        Assert.Equal(("p1", RulesValue.Map([("action", "empty_library_draw_loss")])), (loss.PlayerId, loss.Details));
        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")));

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(TurnStep.PrecombatMain, game.Turn.Step);
        Assert.Equal("p2", game.PriorityPlayerId);
    }

    [Fact]
    [Rule("800.4j")]
    [Rule("800.4a")]
    [Rule("504.1")]
    public void ADrawStepWhoseActivePlayerLostDoesNotWaitForTheirDraw()
    {
        var game = TestGames.PassPriorityRound(TestGames.CompleteSetup(TestGames.New("seed-lost-drawer")));
        Assert.True(game.DrawStepPending("p1"));

        game = game.LosePlayer("p1", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)).NormalizePriorityAfterStateBasedActions();
        Assert.False(game.DrawStepPending("p1"));
        Assert.Equal("p2", game.PriorityPlayerId);

        game = TestGames.ApplyAll(game, Pass("p2"), Pass("p3"), Pass("p4"));
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Main, Step = TurnStep.PrecombatMain }, game.Turn);
        Assert.Equal("p2", game.PriorityPlayerId);
    }

    [Fact]
    [Rule("104.1")]
    public void AFinishedGameRefusesDirectActions()
    {
        var setup = TestGames.New("seed-finished") with { Status = GameStatus.Finished };
        AssertFails(RulesErrorCodes.GameNotActive, RulesEngine.ApplyAction(setup, TestGames.Action("keep_hand", "p1", "keep_hand")));
        AssertFails(RulesErrorCodes.GameNotActive, RulesEngine.ApplyAction(setup, TestGames.Action("mulligan", "p1", "mulligan")));
        AssertFails(RulesErrorCodes.GameNotActive, setup.BottomOpeningHandCards("p1", TextList()));

        var drawStep = TestGames.PassPriorityRound(TestGames.CompleteSetup(TestGames.New("seed-finished"))) with { Status = GameStatus.Finished };
        AssertFails(RulesErrorCodes.GameNotActive, RulesEngine.ApplyAction(drawStep, Draw("p1")));
        var drawn = TestGames.ApplyAll(drawStep with { Status = GameStatus.Waiting }, Draw("p1")) with { Status = GameStatus.Finished };
        AssertFails(RulesErrorCodes.GameNotActive, RulesEngine.ApplyAction(drawn, Pass("p1")));
    }

    [Fact]
    [Rule("800.4j")]
    [Rule("800.4a")]
    [Rule("101.4")]
    public void ALostActivePlayerPassesTheNextTurnToTheSeatAfterTheirs()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-lost-active"));

        var lastSeatLost = AtStep(game, TurnPhase.Ending, TurnStep.EndStep, "p4")
            .LosePlayer("p4", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null))
            .NormalizePriorityAfterStateBasedActions();
        Assert.Equal("p1", lastSeatLost.PriorityPlayerId);
        lastSeatLost = TestGames.ApplyAll(lastSeatLost, Pass("p1"), Pass("p2"), Pass("p3"));
        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, lastSeatLost.Turn);
        Assert.Equal("p1", lastSeatLost.ActivePlayerId);
        Assert.Equal("p1", lastSeatLost.PriorityPlayerId);

        var firstSeatLost = AtStep(game, TurnPhase.Ending, TurnStep.EndStep)
            .LosePlayer("p1", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null))
            .NormalizePriorityAfterStateBasedActions();
        Assert.Equal("p2", firstSeatLost.PriorityPlayerId);
        firstSeatLost = TestGames.ApplyAll(firstSeatLost, Pass("p2"), Pass("p3"), Pass("p4"));
        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, firstSeatLost.Turn);
        Assert.Equal("p2", firstSeatLost.ActivePlayerId);
        Assert.Equal("p2", firstSeatLost.PriorityPlayerId);
    }

    [Fact]
    [Rule("502.3")]
    public void NewTurnsUntapTheNewActivePlayersPermanents()
    {
        var rock = new ObjectCharacteristics
        {
            Abilities = [new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction("C", 1, null, null)], null, [])],
        };
        var game = TestGames.CompleteSetup(TestGames.New("seed-turn-untap"));
        game = WithBattlefield(game, "p1", [TestCards.Card("old-active-rock", "Old Active Rock")], static card => card with { Tapped = true });
        game = WithBattlefield(game, "p2", [TestCards.Card("test-rock", "Test Rock", rock)], static card => card with { Tapped = true });
        game = AtStep(game, TurnPhase.Ending, TurnStep.EndStep);

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal("p2", game.ActivePlayerId);
        Assert.Equal("p2", game.PriorityPlayerId);
        Assert.True(Assert.Single(game.Players["p1"].Zones.Battlefield).Tapped);
        Assert.False(Assert.Single(game.Players["p2"].Zones.Battlefield).Tapped);
        Assert.Contains(game.Events, static e => e.Type == GameEventTypes.PermanentsUntapped && e.PlayerId == "p2");
    }

    [Fact]
    [Rule("502.3")]
    public void AStaticUntapNamesThePermanentThatHasIt()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-cause-static-untap"));
        game = WithBattlefield(
            game,
            "p1",
            [
                TestCards.Card("unwinding-clock", "Unwinding Clock", new ObjectCharacteristics
                {
                    CardTypes = ["Artifact"],
                    Effects = [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")],
                }),
            ],
            static card => card with { Tapped = true });
        game = WithBattlefield(game, "p2", [TestCards.Card("rock", "Rock", new ObjectCharacteristics { CardTypes = ["Artifact"] })], static card => card with { Tapped = true });

        game = TestGames.PassPriorityRound(AtStep(game, TurnPhase.Ending, TurnStep.EndStep));

        var untaps = game.Events.Where(static gameEvent => gameEvent.Type == GameEventTypes.PermanentsUntapped).ToImmutableArray();
        CauseAssert.Is(Assert.Single(untaps, static gameEvent => gameEvent.PlayerId == "p2").Cause, EventCauseKind.TurnRule);
        CauseAssert.Is(
            Assert.Single(untaps, static gameEvent => gameEvent.PlayerId == "p1").Cause,
            EventCauseKind.TurnRule,
            "p1",
            sourceObjectId: "p1:battlefield:0",
            sourceCardId: "unwinding-clock",
            effect: "static_untap");
    }

    [Fact]
    [Rule("502.3")]
    [Rule("604.1")]
    public void StaticArtifactUntapEffectsUntapControllerArtifactsOnOtherPlayersTurns()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-static-artifact-untap"));
        game = WithBattlefield(
            game,
            "p1",
            [
                TestCards.Card("unwinding-clock", "Unwinding Clock", new ObjectCharacteristics
                {
                    CardTypes = ["Artifact"],
                    Effects = [new StaticUntapEffect("controller_artifacts", "each_other_player_untap_step")],
                }),
                TestCards.Card("artifact-creature", "Artifact Creature", new ObjectCharacteristics { CardTypes = ["Artifact", "Creature"] }),
                TestCards.Card("nonartifact-creature", "Nonartifact Creature", new ObjectCharacteristics { CardTypes = ["Creature"] }),
            ],
            static card => card with { Tapped = true, SummoningSick = card.CardId == "artifact-creature" });
        game = WithBattlefield(
            game,
            "p2",
            [TestCards.Card("active-player-rock", "Active Player Rock", new ObjectCharacteristics { CardTypes = ["Artifact"] })],
            static card => card with { Tapped = true });
        game = AtStep(game, TurnPhase.Ending, TurnStep.EndStep);

        game = TestGames.PassPriorityRound(game);

        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, game.Turn);
        Assert.Equal("p2", game.ActivePlayerId);
        Assert.Equal(
            [("unwinding-clock", false, false), ("artifact-creature", false, true), ("nonartifact-creature", true, false)],
            game.Players["p1"].Zones.Battlefield.Select(static card => (card.CardId, card.Tapped, card.SummoningSick)));
        Assert.False(Assert.Single(game.Players["p2"].Zones.Battlefield).Tapped);
        Assert.Contains(game.Events, static e => e.Type == GameEventTypes.PermanentsUntapped && e.PlayerId == "p1" &&
                                                 e.Details == RulesValue.Map([("count", 2L), ("reason", "static_untap"), ("scope", "controller_artifacts")]));
        Assert.Contains(game.Events, static e => e.Type == GameEventTypes.PermanentsUntapped && e.PlayerId == "p2" && e.Details == RulesValue.Map([("count", 1L)]));
    }

    [Fact]
    [Rule("106.4")]
    [Rule("500.5")]
    [Rule("605.3")]
    public void ManaPoolsEmptyWhenTheStepAdvances()
    {
        var rock = new ObjectCharacteristics
        {
            Abilities = [new ManaAbility(new ManaAbilityCost(true, null, null), [new ManaProduction("C", 2, null, null)], null, [])],
        };
        var game = AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New("seed-pool-clear")));
        game = WithBattlefield(game, "p1", [TestCards.Card("test-rock", "Test Rock", rock)]);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));
        Assert.Equal(2, game.ManaPools["p1"].Colorless);

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(new TurnState { Number = 1, Phase = TurnPhase.Combat, Step = TurnStep.BeginningOfCombat }, game.Turn);
        Assert.Equal(0, game.ManaPools["p1"].Colorless);
    }

    [Fact]
    [Rule("106.4")]
    [Rule("500.5")]
    [Rule("120.6")]
    [Rule("514.2")]
    [Rule("305.2")]
    public void AdvancingAStepEmptiesEveryManaPoolAndANewTurnClearsDamageAndLandPlays()
    {
        var game = AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New("seed-pool-clear-direct")));
        game = game with
        {
            ManaPools = game.ManaPools.SetItem("p1", new ManaPool { Colorless = 2 }).SetItem("p3", new ManaPool { Red = 1 }),
            LandPlays = game.LandPlays.SetItem("p1", 1),
        };
        game = WithBattlefield(game, "p3", [TestCards.Card("bear", "Bear", TestCards.Creature(2, 2))], static card => card with { Damage = 1 });

        game = TestGames.PassPriorityRound(game);
        Assert.Equal(TurnStep.BeginningOfCombat, game.Turn.Step);
        Assert.All(game.ManaPools.Values, static pool => Assert.Equal(TestGames.Canonical(new ManaPool()), TestGames.Canonical(pool)));
        Assert.Equal(1, Assert.Single(game.Players["p3"].Zones.Battlefield).Damage);

        game = TestGames.PassPriorityRound(AtStep(game, TurnPhase.Ending, TurnStep.EndStep));
        Assert.Equal(0, Assert.Single(game.Players["p3"].Zones.Battlefield).Damage);
        Assert.Empty(game.LandPlays);
    }
}
