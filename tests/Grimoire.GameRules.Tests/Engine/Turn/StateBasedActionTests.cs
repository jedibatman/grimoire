using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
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

    [Fact]
    public void StateBasedActionsMovePriorityAwayFromLostPlayers()
    {
        var game = TestGames.New("seed-9", TestGames.SeatsWithLibraries(["island"], ["forest"], ["swamp"], []));
        game = WithPlayer(game with { PriorityPlayerId = "p2", PriorityPassPlayerIds = ["p1", "p2"] }, "p2", static player => player with { Life = 0 });

        game = game.CheckStateBasedActions();

        // Priority goes to the next living seat after the lost player's (rule 800.4a, Behavior Change 25).
        Assert.Equal("p3", game.PriorityPlayerId);
        Assert.Equal(["p1"], game.PriorityPassPlayerIds);
        AssertFails(RulesErrorCodes.NotPriorityPlayer, RulesEngine.ApplyAction(game, Draw("p2")));
        var staleLostPriority = game with { PriorityPlayerId = "p2" };
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(staleLostPriority, Draw("p2")));
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(staleLostPriority, Pass("p2")));
    }

    [Fact]
    public void StateBasedActionsMakePlayersWhoDrewFromAnEmptyLibraryLose()
    {
        var game = TestGames.New("seed-empty-draw-loss");
        game = game with { Turn = game.Turn with { EmptyLibraryDrawPlayerIds = ["p2"] } };

        var checkedGame = game.CheckStateBasedActions();

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Empty(checkedGame.Turn.EmptyLibraryDrawPlayerIds);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == "state_based_action_applied" && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "empty_library_draw_loss")]));
        Assert.Equal(RulesValue.List(["p2"]), checkedGame.Events[^1].Details.Entries["applied"]);
    }

    [Fact]
    public void StateBasedActionsMarkZeroLifePlayersAsLost()
    {
        var game = WithPlayer(TestGames.New("seed-7"), "p2", static player => player with { Life = 0 });

        var checkedGame = game.CheckStateBasedActions();

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == "state_based_action_applied" && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "player_lost")]));
        var summary = checkedGame.Events[^1];
        Assert.Equal("state_based_actions_checked", summary.Type);
        Assert.Equal(RulesValue.List(["p2"]), summary.Details.Entries["applied"]);
    }

    [Fact]
    public void StateBasedActionsMoveLethallyDamagedAndZeroToughnessCreatures()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-creature-sba"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, static card => card.CardId == "zero-toughness" ? card : card with { Damage = 2 });

        var checkedGame = game.CheckStateBasedActions();

        AssertLethalCreaturesMoved(checkedGame);
        var cleanup = TestGames.PassPriorityRound(AtStep(checkedGame, TurnPhase.Ending, TurnStep.EndStep));
        Assert.Equal(new TurnState { Number = 2, Phase = TurnPhase.Beginning, Step = TurnStep.Upkeep }, cleanup.Turn);
        var survivor = Assert.Single(cleanup.Players["p1"].Zones.Battlefield);
        Assert.Equal(("survivor", 0L), (survivor.CardId, survivor.Damage));
    }

    [Fact]
    public void ACommanderThatWouldDieStaysWithADeferralWhileOtherActionsApply()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-commander-sba"));
        game = WithBattlefield(
            game,
            "p1",
            [
                new SeatCard { CardId = "niv", CommanderDesignationId = "p1:commander:0", Characteristics = TestCards.Creature(2, 2) },
                TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)),
            ],
            static card => card with { Damage = 2 });
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });
        var eventCount = game.Events.Count;

        game = game.CheckStateBasedActions();

        Assert.Equal(
            ["state_based_action_applied", "state_based_action_deferred", "state_based_action_applied", "state_based_actions_checked"],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        var deferred = Assert.Single(game.Events, static e => e.Type == "state_based_action_deferred");
        Assert.Equal(("p1", "p1:battlefield:0"), (deferred.PlayerId, deferred.ObjectId));
        Assert.Equal(
            RulesValue.Map(
            [
                ("action", "creature_lethal_damage"),
                ("card_id", "niv"),
                ("commander_designation_id", "p1:commander:0"),
                ("reason", DeferredEffectReasons.CommanderReplacementRequired),
            ]),
            deferred.Details);
        Assert.Equal("niv", Assert.Single(game.Players["p1"].Zones.Battlefield).CardId);
        Assert.Equal("damaged-creature", Assert.Single(game.Players["p1"].Zones.Graveyard).CardId);
        Assert.True(game.Players["p2"].HasLost);

        // A later check reports the commander again, once.
        eventCount = game.Events.Count;
        game = game.CheckStateBasedActions();
        Assert.Equal(["state_based_action_deferred", "state_based_actions_checked"], game.Events.Skip(eventCount).Select(static e => e.Type));
    }

    [Fact]
    public void StateBasedActionsRepeatUntilNoneApplies()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-sba-repeat"));
        game = WithBattlefield(game, "p2", [TestCards.Card("frail-creature", characteristics: TestCards.Creature(2, 1))], static card => card with { Damage = 2 });
        game = WithBattlefield(game, "p3", [new SeatCard { CardId = "armor", AttachedToId = "p2:battlefield:0", Characteristics = TestCards.Attachment(TestCards.HostPowerToughness(0, 2)) }]);
        game = WithPlayer(game, "p3", static player => player with { Life = 0 });
        var eventCount = game.Events.Count;

        game = AssertSuccess(ApplyLegal(game, "p1", "pass_priority"));

        // p3's loss takes the Aura away, and the second pass of the same check kills the creature (rule 704.3).
        Assert.Equal(
            ["priority_passed", "state_based_action_applied", "state_based_actions_checked", "state_based_action_applied", "state_based_actions_checked"],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        Assert.True(game.Players["p3"].HasLost);
        Assert.Empty(game.Players["p3"].Zones.Battlefield);
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("frail-creature", Assert.Single(game.Players["p2"].Zones.Graveyard).CardId);
    }

    [Fact]
    public void LethallyDamagedAndZeroToughnessCreaturesGoToTheirOwnersGraveyards()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-creature-sba-direct"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, static card => card.CardId == "zero-toughness" ? card : card with { Damage = 2 });

        AssertLethalCreaturesMoved(game.DestroyLethallyDamagedCreatures());
    }

    [Fact]
    public void IndestructibleCreaturesSurviveLethalDamageButNotZeroToughness()
    {
        var indestructible = TestCards.Creature(2, 2) with { Effects = [new IndestructibleEffect()] };
        var game = TestGames.CompleteSetup(TestGames.New("seed-indestructible-sba"));
        game = WithBattlefield(game, "p2", [TestCards.Card("indestructible-creature", characteristics: indestructible)], static card => card with { Damage = 3 });

        var damaged = game.DestroyLethallyDamagedCreatures();
        Assert.Equal(3, Assert.Single(damaged.Players["p2"].Zones.Battlefield).Damage);
        Assert.Empty(damaged.Players["p2"].Zones.Graveyard);

        var zeroToughness = EditZone(damaged, "p2", Zone.Battlefield, static card => card with
        {
            Characteristics = card.Characteristics with { Toughness = 0 },
        });
        var destroyed = zeroToughness.DestroyLethallyDamagedCreatures();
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

        var survived = game.DestroyLethallyDamagedCreatures();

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

    [Fact]
    public void APlayerAtZeroLifeAfterAManaAbilityLosesBeforeAnyoneGetsPriority()
    {
        var painful = TapFor(Produce("B")) with { Cost = new ManaAbilityCost(true, null, 1) };
        var game = WithLife(WithBattlefield(MainPhase(seed: "seed-mana-life-loss"), "p1", [TestCards.Card("painful-land", "Painful Land", TestCards.Land() with { Abilities = [painful] })]), "p1", 1);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));

        AssertLostBeforePriority(game, "p1", "p2", "player_lost");
    }

    [Fact]
    public void APlayerAtZeroLifeAfterALifeCostActivationLosesBeforeAnyoneGetsPriority()
    {
        var ability = new ActivatedAbility(new ActivationCost(false, false, false, null, 2, false), [new DrawCardsEffect(1, false, "controller", null)], Zone.Battlefield);
        var game = WithLife(WithBattlefield(MainPhase(seed: "seed-activation-life-loss"), "p1", [TestCards.Card("blood-idol", "Blood Idol", Permanent([ability]))]), "p1", 2);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:battlefield:0:0"));

        AssertLostBeforePriority(game, "p1", "p2", "player_lost");
        Assert.Empty(game.Stack);
    }

    [Fact]
    public void LethalDamageMarkedOutsideResolutionIsProcessedBeforePriority()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-marked-damage"));
        game = WithBattlefield(game, "p2", [TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)), TestCards.Card("survivor", characteristics: TestCards.Creature(2, 3))], static card => card with { Damage = 2 });
        var eventCount = game.Events.Count;

        game = AssertSuccess(ApplyLegal(game, "p1", "pass_priority"));

        Assert.Equal(["priority_passed", "state_based_action_applied", "state_based_actions_checked"], game.Events.Skip(eventCount).Select(static e => e.Type));
        Assert.Equal("survivor", Assert.Single(game.Players["p2"].Zones.Battlefield).CardId);
        Assert.Equal("damaged-creature", Assert.Single(game.Players["p2"].Zones.Graveyard).CardId);
        Assert.Equal("p2", game.PriorityPlayerId);

        // With nothing left to apply, the next pass adds no check.
        eventCount = game.Events.Count;
        game = AssertSuccess(ApplyLegal(game, "p2", "pass_priority"));
        Assert.Equal(["priority_passed"], game.Events.Skip(eventCount).Select(static e => e.Type));
    }

    [Theory]
    [InlineData("pass_priority")]
    [InlineData("activate_mana:p1:battlefield:1:0")]
    [InlineData("activate:p1:battlefield:2:0")]
    [InlineData("play_land")]
    public void ACommanderWithLethalDamageDoesNotBlockTheNextAction(string actionId)
    {
        var tapToDraw = new ActivatedAbility(new ActivationCost(true, false, false, null, null, false), [new DrawCardsEffect(1, false, "controller", null)], Zone.Battlefield);
        var game = WithBattlefield(
            MainPhase(seed: "seed-commander-marked-damage"),
            "p1",
            [
                new SeatCard { CardId = "niv", CommanderDesignationId = "p1:commander:0", Characteristics = TestCards.Creature(2, 2) },
                TestCards.Card("forest", "Forest", TestCards.Land("Forest") with { Abilities = [TapFor(Produce("G"))] }),
                TestCards.Card("idol", "Idol", Permanent([tapToDraw])),
            ],
            static card => card.CardId == "niv" ? card with { Damage = 2 } : card);
        game = TestGames.WithZone(game, "p1", Zone.Hand, TestCards.Card("plains", characteristics: TestCards.Land("Plains")));
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });

        game = AssertSuccess(ApplyLegal(game, "p1", actionId == "play_land" ? "play_land:p1:hand:0" : actionId));

        Assert.True(game.Players["p2"].HasLost);
        Assert.Equal("state_based_actions_checked", game.Events[^1].Type);
        Assert.Equal("niv", game.Players["p1"].Zones.Battlefield.Single(static card => card.CommanderDesignationId is not null).CardId);
        Assert.Equal(2, game.Players["p1"].Zones.Battlefield.Single(static card => card.CardId == "niv").Damage);
        Assert.Single(game.Events, static e => e.Type == "state_based_action_deferred");
    }

    [Fact]
    public void NoStateBasedCheckRunsWhileSetupIsOpenOrAfterTheGameFinishes()
    {
        var setup = WithPlayer(TestGames.New("seed-setup-zero-life"), "p2", static player => player with { Life = 0 });
        Assert.Same(setup, setup.CheckStateBasedActionsBeforePriority());

        var finished = WithPlayer(TestGames.CompleteSetup(TestGames.New("seed-finished-zero-life")), "p2", static player => player with { Life = 0 }) with { Status = GameStatus.Finished };
        Assert.Same(finished, finished.CheckStateBasedActionsBeforePriority());
    }

    private static void AssertLostBeforePriority(GameState game, string loserId, string nextPriorityId, string lossType)
    {
        Assert.Equal(0, game.Players[loserId].Life);
        Assert.True(game.Players[loserId].HasLost);
        Assert.Contains(game.Events, e => e.Type == "state_based_action_applied" && e.PlayerId == loserId && e.Details == RulesValue.Map([("action", lossType)]));
        Assert.Equal("state_based_actions_checked", game.Events[^1].Type);
        Assert.Equal(nextPriorityId, game.PriorityPlayerId);
        Assert.Empty(RulesEngine.LegalActions(game, loserId, Viewer.Seat(loserId)));
        Assert.Contains(RulesEngine.LegalActions(game, nextPriorityId, Viewer.Seat(nextPriorityId)), static action => action.Type == "pass_priority");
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
