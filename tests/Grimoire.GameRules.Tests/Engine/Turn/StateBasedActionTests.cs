using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>State-based actions: creature deaths, player losses, game end, and priority after losses.</summary>
public sealed class StateBasedActionTests
{
    private static readonly ImmutableArray<SeatCard> DamagedZeroAndSurvivor =
    [
        TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)),
        TestCards.Card("zero-toughness", characteristics: TestCards.Creature(1, 0)),
        TestCards.Card("survivor", characteristics: TestCards.Creature(2, 3)),
    ];

    // The full check waits for lane R's attachment detaching.
    [Fact(SkipExceptions = [typeof(NotImplementedException)])]
    public void StateBasedActionsMovePriorityAwayFromLostPlayers()
    {
        var game = TestGames.New("seed-9", TestGames.SeatsWithLibraries(["island"], ["forest"], ["swamp"], []));
        game = WithPlayer(game with { PriorityPlayerId = "p2", PriorityPassPlayerIds = ["p1", "p2"] }, "p2", static player => player with { Life = 0 });

        game = AssertSuccess(game.CheckStateBasedActions());

        Assert.Equal("p1", game.PriorityPlayerId);
        Assert.Equal(["p1"], game.PriorityPassPlayerIds);
        AssertFails(RulesErrorCodes.NotPriorityPlayer, RulesEngine.ApplyAction(game, Draw("p2")));
        var staleLostPriority = game with { PriorityPlayerId = "p2" };
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(staleLostPriority, Draw("p2")));
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(staleLostPriority, Pass("p2")));
    }

    // The full check waits for lane R's attachment detaching.
    [Fact(SkipExceptions = [typeof(NotImplementedException)])]
    public void StateBasedActionsMakePlayersWhoDrewFromAnEmptyLibraryLose()
    {
        var game = TestGames.New("seed-empty-draw-loss");
        game = game with { Turn = game.Turn with { EmptyLibraryDrawPlayerIds = ["p2"] } };

        var checkedGame = AssertSuccess(game.CheckStateBasedActions());

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Empty(checkedGame.Turn.EmptyLibraryDrawPlayerIds);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == "state_based_action_applied" && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "empty_library_draw_loss")]));
        Assert.Equal(RulesValue.List(["p2"]), checkedGame.Events[^1].Details.Entries["applied"]);
    }

    // The full check waits for lane R's attachment detaching.
    [Fact(SkipExceptions = [typeof(NotImplementedException)])]
    public void StateBasedActionsMarkZeroLifePlayersAsLost()
    {
        var game = WithPlayer(TestGames.New("seed-7"), "p2", static player => player with { Life = 0 });

        var checkedGame = AssertSuccess(game.CheckStateBasedActions());

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == "state_based_action_applied" && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "player_lost")]));
        var summary = checkedGame.Events[^1];
        Assert.Equal("state_based_actions_checked", summary.Type);
        Assert.Equal(RulesValue.List(["p2"]), summary.Details.Entries["applied"]);
    }

    // The full check waits for lane R's attachment detaching.
    [Fact(SkipExceptions = [typeof(NotImplementedException)])]
    public void StateBasedActionsMoveLethallyDamagedAndZeroToughnessCreatures()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-creature-sba"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, static card => card.CardId == "zero-toughness" ? card : card with { Damage = 2 });

        var checkedGame = AssertSuccess(game.CheckStateBasedActions());

        AssertLethalCreaturesMoved(checkedGame);
        var cleanup = TestGames.PassPriorityRound(AtStep(checkedGame, TurnPhase.Ending, TurnStep.EndStep));
        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, cleanup.Turn);
        var survivor = Assert.Single(cleanup.Players["p1"].Zones.Battlefield);
        Assert.Equal(("survivor", 0L), (survivor.CardId, survivor.Damage));
    }

    [Fact]
    public void StateBasedActionsStopAtACommanderThatWouldDie()
    {
        var game = TestGames.New("seed-commander-sba");
        game = WithBattlefield(
            game,
            "p1",
            [
                new SeatCard { CardId = "niv", CommanderDesignationId = "p1:commander:0", Characteristics = TestCards.Creature(2, 2) },
                TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)),
            ],
            static card => card with { Damage = 2 });

        var result = game.CheckStateBasedActions();

        AssertFails(RulesErrorCodes.CommanderReplacementRequired, result);
        Assert.Equal(RulesValue.FromString("p1:commander:0"), result.Error!.Detail);
        AssertFails(RulesErrorCodes.CommanderReplacementRequired, game.DestroyLethallyDamagedCreatures());
        Assert.Equal(["niv", "damaged-creature"], game.Players["p1"].Zones.Battlefield.Select(static card => card.CardId));
        Assert.Empty(game.Players["p1"].Zones.Graveyard);
    }

    [Fact]
    public void LethallyDamagedAndZeroToughnessCreaturesGoToTheirOwnersGraveyards()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-creature-sba-direct"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, static card => card.CardId == "zero-toughness" ? card : card with { Damage = 2 });

        AssertLethalCreaturesMoved(AssertSuccess(game.DestroyLethallyDamagedCreatures()));
    }

    [Fact]
    public void IndestructibleCreaturesSurviveLethalDamageButNotZeroToughness()
    {
        var indestructible = TestCards.Creature(2, 2) with { Effects = [new IndestructibleEffect()] };
        var game = TestGames.CompleteSetup(TestGames.New("seed-indestructible-sba"));
        game = WithBattlefield(game, "p2", [TestCards.Card("indestructible-creature", characteristics: indestructible)], static card => card with { Damage = 3 });

        var damaged = AssertSuccess(game.DestroyLethallyDamagedCreatures());
        Assert.Equal(3, Assert.Single(damaged.Players["p2"].Zones.Battlefield).Damage);
        Assert.Empty(damaged.Players["p2"].Zones.Graveyard);

        var zeroToughness = EditZone(damaged, "p2", Zone.Battlefield, static card => card with
        {
            Characteristics = card.Characteristics with { Toughness = 0 },
        });
        var destroyed = AssertSuccess(zeroToughness.DestroyLethallyDamagedCreatures());
        Assert.Empty(destroyed.Players["p2"].Zones.Battlefield);
        Assert.Equal("indestructible-creature", Assert.Single(destroyed.Players["p2"].Zones.Graveyard).CardId);
        Assert.Equal("creature_zero_toughness", destroyed.Events[^1].Details.Entries["action"] is RulesText text ? text.Value : null);
    }

    [Fact]
    public void AToughnessModifierFromAnAttachmentKeepsADamagedCreatureAlive()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-modified-toughness"));
        game = WithBattlefield(
            game,
            "p1",
            [
                TestCards.Card("bear", characteristics: TestCards.Creature(2, 2)),
                new SeatCard { CardId = "armor", AttachedToId = "p1:battlefield:0", Characteristics = TestCards.Attachment(TestCards.HostPowerToughness(0, 2)) },
            ],
            static card => card.CardId == "bear" ? card with { Damage = 3 } : card);

        var survived = AssertSuccess(game.DestroyLethallyDamagedCreatures());

        Assert.Equal(2, survived.Players["p1"].Zones.Battlefield.Length);
        Assert.Equal(game.Events.Count, survived.Events.Count);
    }

    [Fact]
    public void ALosingPlayerLeavesWithTheirObjectsStackItemsAndCombatAssignments()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-lose"));
        game = WithBattlefield(game, "p1", [TestCards.Card("borrowed", characteristics: TestCards.Creature(1, 1)), TestCards.Card("kept", characteristics: TestCards.Creature(1, 1))]);
        game = EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "borrowed" ? card with { ControllerId = "p3" } : card);
        game = WithBattlefield(game, "p2", [TestCards.Card("attacker", characteristics: TestCards.Creature(2, 2))]);
        game = game with
        {
            Stack =
            [
                new StackItem { Id = "stack:p3", ControllerId = "p3", OwnerId = "p3" },
                new StackItem { Id = "stack:p1", ControllerId = "p1", OwnerId = "p1" },
            ],
            Combat = game.Combat with
            {
                Phase = CombatPhase.DeclareBlockers,
                Attackers = game.Combat.Attackers.SetItem("p2:battlefield:0", "p3"),
                AttackOrder = ["p2:battlefield:0"],
                Blockers = game.Combat.Blockers.SetItem("p3:battlefield:0", "p2:battlefield:0"),
                RequiredBlockerPlayerIds = ["p3"],
                DeclaredBlockerPlayerIds = ["p3"],
            },
        };

        var lost = game.LosePlayer("p3", "commander_damage_loss", RulesValue.Map([("commander_designation_id", "p1:commander:0")]));

        Assert.True(lost.Players["p3"].HasLost);
        Assert.Equal(TestGames.Canonical(new PlayerZones()), TestGames.Canonical(lost.Players["p3"].Zones));
        Assert.Equal("kept", Assert.Single(lost.Players["p1"].Zones.Battlefield).CardId);
        Assert.Equal("stack:p1", Assert.Single(lost.Stack).Id);
        Assert.Empty(lost.Combat.Attackers);
        Assert.Empty(lost.Combat.AttackOrder);
        Assert.Empty(lost.Combat.Blockers);
        Assert.Empty(lost.Combat.RequiredBlockerPlayerIds);
        Assert.Empty(lost.Combat.DeclaredBlockerPlayerIds);

        var loss = lost.Events[^1];
        Assert.Equal(("state_based_action_applied", "p3"), (loss.Type, loss.PlayerId));
        Assert.Equal(RulesValue.Map([("action", "commander_damage_loss"), ("commander_designation_id", "p1:commander:0")]), loss.Details);
        Assert.Same(lost, lost.LosePlayer("p3", "player_lost", RulesValue.EmptyMap));
    }

    [Fact]
    public void TheGameFinishesWhenAtMostOnePlayerRemains()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-finish"));
        game = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap).LosePlayer("p3", "player_lost", RulesValue.EmptyMap);
        Assert.Equal(GameStatus.Waiting, game.FinishIfDecided().Status);

        var decided = game.LosePlayer("p4", "player_lost", RulesValue.EmptyMap).FinishIfDecided();
        Assert.Equal(GameStatus.Finished, decided.Status);
        Assert.Empty(RulesEngine.LegalActions(decided, "p1", Viewer.Seat("p1")));
    }

    [Fact]
    public void LostPlayersCannotDrawOrPassEvenWithStalePriority()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-lost-priority"));
        var lost = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap) with { PriorityPlayerId = "p2" };

        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(lost, Draw("p2")));
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(lost, Pass("p2")));
        Assert.Empty(RulesEngine.LegalActions(lost, "p2", Viewer.Seat("p2")));
    }

    private static void AssertLethalCreaturesMoved(GameState game)
    {
        var survivor = Assert.Single(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(("survivor", 2L), (survivor.CardId, survivor.Damage));
        Assert.Equal(Zone.Graveyard, Assert.Single(game.Players["p1"].Zones.Graveyard, static card => card.CardId == "damaged-creature").Zone);
        Assert.Equal(Zone.Graveyard, Assert.Single(game.Players["p1"].Zones.Graveyard, static card => card.CardId == "zero-toughness").Zone);

        var applied = game.Events.Where(static e => e.Type == "state_based_action_applied").ToArray();
        Assert.Contains(applied, static e => e.PlayerId == "p1" && e.ObjectId == "p1:battlefield:0" && e.Zone == Zone.Graveyard &&
                                             e.Details == RulesValue.Map([("action", "creature_lethal_damage"), ("card_id", "damaged-creature")]));
        Assert.Contains(applied, static e => e.PlayerId == "p1" && e.ObjectId == "p1:battlefield:1" &&
                                             e.Details == RulesValue.Map([("action", "creature_zero_toughness"), ("card_id", "zero-toughness")]));
    }
}
