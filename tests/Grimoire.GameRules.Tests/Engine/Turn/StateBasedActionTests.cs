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
    [Rule("704.5a")]
    [Rule("800.4a")]
    [Rule("104.5")]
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
    [Rule("704.5b")]
    [Rule("121.4")]
    public void StateBasedActionsMakePlayersWhoDrewFromAnEmptyLibraryLose()
    {
        var game = TestGames.New("seed-empty-draw-loss");
        game = game with { Turn = game.Turn with { EmptyLibraryDrawPlayerIds = ["p2"] } };

        var checkedGame = game.CheckStateBasedActions();

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Empty(checkedGame.Turn.EmptyLibraryDrawPlayerIds);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "empty_library_draw_loss")]));
        Assert.Equal(RulesValue.List(["p2"]), checkedGame.Events[^1].Details.Entries["applied"]);
    }

    [Fact]
    [Rule("704.5a")]
    public void StateBasedActionsMarkZeroLifePlayersAsLost()
    {
        var game = WithPlayer(TestGames.New("seed-7"), "p2", static player => player with { Life = 0 });

        var checkedGame = game.CheckStateBasedActions();

        Assert.True(checkedGame.Players["p2"].HasLost);
        Assert.Contains(checkedGame.Events, static e =>
            e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == "p2" && e.Details == RulesValue.Map([("action", "player_lost")]));
        var summary = checkedGame.Events[^1];
        Assert.Equal(GameEventTypes.StateBasedActionsChecked, summary.Type);
        Assert.Equal(RulesValue.List(["p2"]), summary.Details.Entries["applied"]);
    }

    [Fact]
    [Rule("704.5f")]
    [Rule("704.5g")]
    [Rule("120.6")]
    [Rule("514.2")]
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
    [Rule("704.5f")]
    public void AZeroToughnessDeathCarriesNoOrigin()
    {
        // Both creatures carry a recorded damage cause: the zero-toughness death must still have no
        // origin, while the lethal-damage death carries its recorded cause.
        var damage = EventCause.Combat(null);
        var game = TestGames.CompleteSetup(TestGames.New("seed-cause-zero-toughness"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, card => card.CardId == "survivor" ? card : card with { Damage = 2, DamageCause = damage });

        game = game.CheckStateBasedActions();

        var deaths = game.Events.Where(static gameEvent => gameEvent.Type == GameEventTypes.StateBasedActionApplied).ToImmutableArray();
        var zero = Assert.Single(deaths, static gameEvent => gameEvent.Details.Entries["action"] == (RulesValue)"creature_zero_toughness");
        Assert.Null(CauseAssert.StateBased(zero.Cause));
        var lethal = Assert.Single(deaths, static gameEvent => gameEvent.Details.Entries["action"] == (RulesValue)"creature_lethal_damage");
        Assert.Equal(damage, CauseAssert.StateBased(lethal.Cause));
        Assert.Null(CauseAssert.StateBased(game.Events[^1].Cause));
        Assert.Equal(GameEventTypes.StateBasedActionsChecked, game.Events[^1].Type);
    }

    [Fact]
    [Rule("704.5g")]
    [Rule("704.5f")]
    public void LethalDamageAndZeroToughnessDeathsRecordTheirMovesBeforeTheirActions()
    {
        var damage = EventCause.Combat(null);
        var game = TestGames.CompleteSetup(TestGames.New("seed-zone-sba-deaths"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, card => card.CardId == "damaged-creature" ? card with { Damage = 2, DamageCause = damage } : card);
        var before = game;

        game = game.CheckStateBasedActions();

        Assert.Equal(
            [
                GameEventTypes.ObjectZoneChanged, GameEventTypes.ObjectZoneChanged, GameEventTypes.StateBasedActionApplied,
                GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked,
            ],
            EventAssert.TypesSince(game, before.Events.Count));
        var lethal = EventAssert.ZoneChangeOf(game, "p1:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(lethal, "p1:battlefield:0", "damaged-creature", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.LethalDamage);
        Assert.Equal(damage, CauseAssert.StateBased(lethal.Cause));
        var zero = EventAssert.ZoneChangeOf(game, "p1:battlefield:1", before.Events.Count);
        EventAssert.ZoneChanged(zero, "p1:battlefield:1", "zero-toughness", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.ZeroToughness);
        Assert.Null(CauseAssert.StateBased(zero.Cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("800.4a")]
    [Rule("704.5a")]
    public void APlayerWhoLosesWithPermanentsRecordsTheLossAndNoZoneChange()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-zone-loss"));
        game = WithBattlefield(game, "p2", [TestCards.Card("lost-creature", characteristics: TestCards.Creature(2, 2))]);
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });
        var before = game;

        game = game.CheckStateBasedActions();

        Assert.True(game.Players["p2"].HasLost);
        Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.StateBasedActionApplied), static gameEvent => gameEvent.PlayerId == "p2");
        Assert.Empty(EventAssert.Since(game, before.Events.Count, GameEventTypes.ObjectZoneChanged));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("704.3")]
    [Rule("704.5a")]
    [Rule("704.5g")]
    [Rule("800.4a")]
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
            [
                GameEventTypes.PriorityPassed, GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked,
                GameEventTypes.ObjectZoneChanged, GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked,
            ],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        Assert.True(game.Players["p3"].HasLost);
        Assert.Empty(game.Players["p3"].Zones.Battlefield);
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("frail-creature", Assert.Single(game.Players["p2"].Zones.Graveyard).CardId);
    }

    [Fact]
    [Rule("704.5f")]
    [Rule("704.5g")]
    public void LethallyDamagedAndZeroToughnessCreaturesGoToTheirOwnersGraveyards()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-creature-sba-direct"));
        game = WithBattlefield(game, "p1", DamagedZeroAndSurvivor, static card => card.CardId == "zero-toughness" ? card : card with { Damage = 2 });

        AssertLethalCreaturesMoved(game.DestroyLethallyDamagedCreatures());
    }

    [Fact]
    [Rule("702.12b")]
    [Rule("704.5f")]
    [Rule("704.5g")]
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
    [Rule("704.5g")]
    [Rule("613.4c")]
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
    [Rule("800.4a")]
    [Rule("506.4")]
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

        var lost = game.LosePlayer("p3", "commander_damage_loss", RulesValue.Map([("commander_designation_id", "p1:commander:0")]), EventCause.StateBased(null));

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
        Assert.Equal((GameEventTypes.StateBasedActionApplied, "p3"), (loss.Type, loss.PlayerId));
        Assert.Equal(RulesValue.Map([("action", "commander_damage_loss"), ("commander_designation_id", "p1:commander:0")]), loss.Details);
        Assert.Same(lost, lost.LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)));
    }

    [Fact]
    [Rule("104.2a")]
    public void TheGameFinishesWhenAtMostOnePlayerRemains()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-finish"));
        game = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)).LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));
        Assert.Equal(GameStatus.Waiting, game.FinishIfDecided().Status);

        var decided = game.LosePlayer("p4", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)).FinishIfDecided();
        Assert.Equal(GameStatus.Finished, decided.Status);
        Assert.Empty(RulesEngine.LegalActions(decided, "p1", Viewer.Seat("p1")));
    }

    [Fact]
    [Rule("104.5")]
    public void LostPlayersCannotDrawOrPassEvenWithStalePriority()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-lost-priority"));
        var lost = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)) with { PriorityPlayerId = "p2" };

        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(lost, Draw("p2")));
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(lost, Pass("p2")));
        Assert.Empty(RulesEngine.LegalActions(lost, "p2", Viewer.Seat("p2")));
    }

    [Fact]
    [Rule("605.3")]
    [Rule("119.4")]
    [Rule("704.5a")]
    [Rule("117.5")]
    public void APlayerAtZeroLifeAfterAManaAbilityLosesBeforeAnyoneGetsPriority()
    {
        var painful = TapFor(Produce("B")) with { Cost = new ManaAbilityCost(true, null, 1) };
        var game = WithLife(WithBattlefield(MainPhase(seed: "seed-mana-life-loss"), "p1", [TestCards.Card("painful-land", "Painful Land", TestCards.Land() with { Abilities = [painful] })]), "p1", 1);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate_mana:p1:battlefield:0:0"));

        AssertLostBeforePriority(game, "p1", "p2", "player_lost");
        AssertLifeCostCause(game, "painful-land");
    }

    [Fact]
    [Rule("602.2")]
    [Rule("119.4")]
    [Rule("704.5a")]
    [Rule("117.5")]
    [Rule("800.4a")]
    public void APlayerAtZeroLifeAfterALifeCostActivationLosesBeforeAnyoneGetsPriority()
    {
        var ability = new ActivatedAbility(new ActivationCost(false, false, false, null, 2, false), [new DrawCardsEffect(1, false, "controller", null)], Zone.Battlefield);
        var game = WithLife(WithBattlefield(MainPhase(seed: "seed-activation-life-loss"), "p1", [TestCards.Card("blood-idol", "Blood Idol", Permanent([ability]))]), "p1", 2);

        game = AssertSuccess(ApplyLegal(game, "p1", "activate:p1:battlefield:0:0"));

        AssertLostBeforePriority(game, "p1", "p2", "player_lost");
        Assert.Empty(game.Stack);
        AssertLifeCostCause(game, "blood-idol");
    }

    /// <summary>The life payment and the loss it caused both name the paying permanent with a cost cause.</summary>
    private static void AssertLifeCostCause(GameState game, string cardId)
    {
        var paid = Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.LifePaid);
        CauseAssert.Is(paid.Cause, EventCauseKind.Cost, "p1", sourceObjectId: "p1:battlefield:0", sourceCardId: cardId);
        var loss = Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.StateBasedActionApplied && gameEvent.PlayerId == "p1");
        Assert.Equal(paid.Cause, CauseAssert.StateBased(loss.Cause));
    }

    [Fact]
    [Rule("704.3")]
    [Rule("704.5g")]
    [Rule("117.5")]
    public void LethalDamageMarkedOutsideResolutionIsProcessedBeforePriority()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-marked-damage"));
        game = WithBattlefield(game, "p2", [TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)), TestCards.Card("survivor", characteristics: TestCards.Creature(2, 3))], static card => card with { Damage = 2 });
        var eventCount = game.Events.Count;

        game = AssertSuccess(ApplyLegal(game, "p1", "pass_priority"));

        Assert.Equal(
            [GameEventTypes.PriorityPassed, GameEventTypes.ObjectZoneChanged, GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        Assert.Equal("survivor", Assert.Single(game.Players["p2"].Zones.Battlefield).CardId);
        Assert.Equal("damaged-creature", Assert.Single(game.Players["p2"].Zones.Graveyard).CardId);
        Assert.Equal("p2", game.PriorityPlayerId);

        // With nothing left to apply, the next pass adds no check.
        eventCount = game.Events.Count;
        game = AssertSuccess(ApplyLegal(game, "p2", "pass_priority"));
        Assert.Equal([GameEventTypes.PriorityPassed], game.Events.Skip(eventCount).Select(static e => e.Type));
    }

    [Theory]
    [InlineData("pass_priority")]
    [InlineData("activate_mana:p1:battlefield:1:0")]
    [InlineData("activate:p1:battlefield:2:0")]
    [InlineData("play_land")]
    [Rule("704.3")]
    [Rule("704.5a")]
    [Rule("704.5g")]
    [Rule("903.9a")]
    public void AnActionThatLetsACommanderDieLeavesItsOwnerTheCommandZoneChoice(string actionId)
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
        Assert.Equal(GameEventTypes.StateBasedActionsChecked, game.Events[^1].Type);
        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, static card => card.CardId == "niv");
        Assert.Contains(game.Players["p1"].Zones.Graveyard, static card => card.CardId == "niv");
        Assert.Equal(
            ["choose_commander_zone:p1:battlefield:0:command", "choose_commander_zone:p1:battlefield:0:graveyard"],
            LegalActionIds(game, "p1"));
        Assert.DoesNotContain(game.Events, static e => e.Type == "state_based_action_deferred");
    }

    [Fact]
    [Rule("704.3")]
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
        Assert.Contains(game.Events, e => e.Type == GameEventTypes.StateBasedActionApplied && e.PlayerId == loserId && e.Details == RulesValue.Map([("action", lossType)]));
        Assert.Equal(GameEventTypes.StateBasedActionsChecked, game.Events[^1].Type);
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

        var applied = game.Events.Where(static e => e.Type == GameEventTypes.StateBasedActionApplied).ToArray();
        Assert.Contains(applied, static e => e.PlayerId == "p1" && e.ObjectId == "p1:battlefield:0" && e.Zone == Zone.Graveyard &&
                                             e.Details == RulesValue.Map([("action", "creature_lethal_damage"), ("card_id", "damaged-creature")]));
        Assert.Contains(applied, static e => e.PlayerId == "p1" && e.ObjectId == "p1:battlefield:1" &&
                                             e.Details == RulesValue.Map([("action", "creature_zero_toughness"), ("card_id", "zero-toughness")]));
    }
}
