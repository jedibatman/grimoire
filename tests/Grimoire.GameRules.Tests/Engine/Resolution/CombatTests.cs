using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Resolution.ResolutionTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Resolution;

/// <summary>Combat declarations, combat damage, commander damage, and the combat legal actions.</summary>
public sealed class CombatTests
{
    private const string P1Commander = "p1:commander:0";

    /// <summary>The first player has a 21-power commander and a 2/2; the second player has a 2/2.</summary>
    private static ImmutableArray<Seat> CombatSeats =>
    [
        Seat(
            "p1",
            Copies("blank", 8),
            battlefield:
            [
                Card("commander", Creature(21, 21), commanderDesignationId: P1Commander, name: "Huge Commander"),
                Card("hill-giant", Creature(2, 2), name: "Trading Bear"),
            ],
            commanders: [TestCards.Card("commander") with { CommanderDesignationId = P1Commander }]),
        Seat("p2", battlefield: [Card("bear", Creature(2, 2), name: "Grizzly Bears")], commanders: TestCards.Cards("tymna")),
        Seat("p3"),
        Seat("p4"),
    ];

    private static GameState Started(string seed, ImmutableArray<Seat>? seats = null) =>
        TestGames.CompleteSetup(TestGames.New(seed, seats ?? CombatSeats));

    private static GameState InCombat(string seed, ImmutableArray<Seat>? seats = null) => AssertSuccess(Started(seed, seats).BeginCombat());

    private static long CommanderDamage(GameState game, string playerId, string designationId) =>
        game.Commander.Damage.TryGetValue(playerId, out var byCommander) && byCommander.TryGetValue(designationId, out var damage) ? damage : 0;

    [Fact]
    [Rule("510.2")]
    [Rule("704.5g")]
    [Rule("903.9a")]
    public void LethalCommanderCombatDamageSendsTheCommanderToTheGraveyardAndOffersTheChoice()
    {
        var seats = ImmutableArray.Create(
            Seat("p1", battlefield: [Card("test-commander", Creature(2, 2), commanderDesignationId: P1Commander)], commanders: [TestCards.Card("test-commander") with { CommanderDesignationId = P1Commander }]),
            Seat("p2", battlefield: [Card("test-bear", Creature(2, 2))]),
            Seat("p3"),
            Seat("p4"));
        var game = InCombat("seed-commander-replacement", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"))));
        Assert.Equal(["assign_combat_damage"], LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", "assign_combat_damage"));

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Equal("test-commander", Assert.Single(game.Players["p1"].Zones.Graveyard).CardId);
        Assert.Equal("test-bear", Assert.Single(game.Players["p2"].Zones.Graveyard).CardId);
        Assert.Empty(Events(game, "state_based_action_deferred"));
        Assert.Equal(CombatPhase.Complete, game.Combat.Phase);
        Assert.Equal(
            ["choose_commander_zone:p1:battlefield:0:command", "choose_commander_zone:p1:battlefield:0:graveyard"],
            LegalActionIds(game, "p1"));
        Assert.Empty(LegalActionIds(game, "p2"));

        game = AssertSuccess(ApplyLegal(game, "p1", "choose_commander_zone:p1:battlefield:0:command"));
        var returned = Assert.Single(game.Players["p1"].Zones.Command, static card => card.Id == "p1:battlefield:0");
        Assert.Equal(("test-commander", 0L), (returned.CardId, returned.Damage));
    }

    [Fact]
    [Rule("903.9a")]
    public void AWalkContinuesPastLethalCommanderCombatDamage()
    {
        var seats = ImmutableArray.Create(
            Seat("p1", Copies("blank", 8), battlefield: [Card("test-commander", Creature(2, 2), commanderDesignationId: P1Commander)], commanders: [TestCards.Card("test-commander") with { CommanderDesignationId = P1Commander }]),
            Seat("p2", Copies("blank", 8), battlefield: [Card("test-bear", Creature(2, 2))]),
            Seat("p3", Copies("blank", 8)),
            Seat("p4", Copies("blank", 8)));
        var game = InCombat("seed-commander-walk", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"))));

        var walk = new SeededWalker("walk-commander").Walk(game, 40);

        Assert.Null(walk.Failure);
        Assert.Equal("assign_combat_damage", walk.Log[0].ActionId);
        Assert.StartsWith("choose_commander_zone:p1:battlefield:0:", walk.Log[1].ActionId, StringComparison.Ordinal);
        Assert.Equal(40, walk.Log.Length);
    }

    [Fact]
    [Rule("509.1h")]
    [Rule("510.1c")]
    public void AnAttackerWhoseBlockerLeftDealsNoCombatDamage()
    {
        // Rules 509.1h and 510.1c: the attacker stays blocked and assigns no damage.
        var game = InCombat("seed-blocker-left");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:1"))));
        game = WithBattlefield(game, "p2");

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Empty(Events(game, GameEventTypes.CombatDamageDealt));
        Assert.Equal(0, game.Players["p1"].Zones.Battlefield.Single(static card => card.Id == "p1:battlefield:1").Damage);
    }

    [Fact]
    [Rule("506.4")]
    [Rule("510.1")]
    public void AnAttackerThatLeftTheBattlefieldIsSkipped()
    {
        var game = InCombat("seed-attacker-left");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));
        game = game.WithPlayer(game.Players["p1"] with
        {
            Zones = game.Players["p1"].Zones with { Battlefield = [.. game.Players["p1"].Zones.Battlefield.Where(static card => card.Id != "p1:battlefield:1")] },
        });

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Empty(Events(game, GameEventTypes.CombatDamageDealt));
        Assert.Equal(CombatPhase.Complete, game.Combat.Phase);
    }

    [Fact]
    [Rule("800.4a")]
    [Rule("509.1h")]
    [Rule("510.1c")]
    public void ABlockedAttackerStaysBlockedWhenItsBlockerLeavesWithALosingPlayer()
    {
        var game = InCombat("seed-blocker-owner-lost");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:1"))));
        game = EditZone(game, "p2", Zone.Battlefield, static card => card with { OwnerId = "p3" });

        game = game.LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));

        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal("p1:battlefield:1", game.Combat.Blockers["p2:battlefield:0"]);
        game = AssertSuccess(game.AssignCombatDamage());
        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Empty(Events(game, GameEventTypes.CombatDamageDealt));
    }

    [Fact]
    [Rule("509.1a")]
    public void TheBlockersInputAllowsNoMoreRowsThanAttackersCanTake()
    {
        var seats = ImmutableArray.Create(
            Seat("p1", Copies("blank", 8), battlefield: [Card("attacker", Creature(2, 2))]),
            Seat("p2", battlefield: [Card("blocker-a", Creature(1, 1)), Card("blocker-b", Creature(1, 1)), Card("blocker-c", Creature(1, 1))]),
            Seat("p3"),
            Seat("p4"));
        var game = TestGames.PassPriorityRound(TestGames.PassPriorityRound(AdvanceToPrecombatMain(Started("seed-blockers-max", seats))));
        game = AssertSuccess(ApplyLegal(game, "p1", "declare_attackers", ("attackers", Attacks(("p1:battlefield:0", "p2")))));

        var input = Assert.Single(Assert.Single(RulesEngine.LegalActions(game, "p2", Viewer.Seat("p2"))).Inputs);

        // Three blockers could each block, but the one attacker takes only one of them.
        Assert.Equal(3, input.Options.Length);
        Assert.Equal((0L, 1L), (input.Min, input.Max));
        AssertFails(RulesErrorCodes.MultipleBlockersUnsupported,
            ApplyLegal(game, "p2", "declare_blockers", ("blockers", Blocks(("p2:battlefield:0", "p1:battlefield:0"), ("p2:battlefield:1", "p1:battlefield:0")))));
    }

    [Fact]
    [Rule("500.2")]
    [Rule("507.2")]
    [Rule("508.1")]
    public void CombatCanBeDrivenThroughLegalActionsFromTheMainPhase()
    {
        var game = TestGames.PassPriorityRound(AdvanceToPrecombatMain(Started("seed-legal-combat")));
        Assert.Equal((TurnPhase.Combat, TurnStep.BeginningOfCombat), (game.Turn.Phase, game.Turn.Step));
        Assert.Equal(["pass_priority"], LegalActionIds(game, "p1"));

        foreach (var playerId in game.ApnapOrder())
        {
            game = AssertSuccess(ApplyLegal(game, playerId, "pass_priority"));
        }

        Assert.Equal(CombatPhase.DeclareAttackers, game.Combat.Phase);
        Assert.Equal(["declare_attackers"], LegalActionIds(game, "p1"));
        Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.CombatBegun);
    }

    [Fact]
    [Rule("508.1")]
    [Rule("509.1")]
    [Rule("510.1b")]
    [Rule("903.10a")]
    [Rule("704.6c")]
    public void CombatLegalActionsDeclareAttackersBlockersAndDamage()
    {
        var game = TestGames.PassPriorityRound(TestGames.PassPriorityRound(AdvanceToPrecombatMain(Started("seed-legal-combat-actions"))));
        Assert.Equal(CombatPhase.DeclareAttackers, game.Combat.Phase);

        var declare = Assert.Single(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")));
        Assert.Equal(("declare_attackers", "declare_attackers"), (declare.Id, declare.Type));
        Assert.Equal(["attackers"], declare.InputKeys);
        var input = Assert.Single(declare.Inputs);
        Assert.Equal(("attackers", "attackers", false, InputVisibility.Public), (input.Key, input.Kind, input.Required, input.Visibility));
        Assert.Equal((0L, 2L), (input.Min, input.Max));
        Assert.Equal(6, input.Options.Length);
        Assert.Equal("p1:battlefield:0:attacks:p2", input.Options[0].Id);
        Assert.Equal((RulesValue)Row("attacker_id", "p1:battlefield:0", "defending_player_id", "p2"), input.Options[0].Value);
        Assert.Empty(RulesEngine.LegalActions(game, "p2", Viewer.Seat("p2")));

        game = AssertSuccess(ApplyLegal(game, "p1", "declare_attackers", ("attackers", Attacks(("p1:battlefield:0", "p2"), ("p1:battlefield:1", "p2")))));
        Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.AttackersDeclared && gameEvent.PlayerId == "p1");

        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")));
        Assert.Empty(RulesEngine.LegalActions(game, "p3", Viewer.Seat("p3")));
        var block = Assert.Single(RulesEngine.LegalActions(game, "p2", Viewer.Seat("p2")));
        Assert.Equal("declare_blockers", block.Id);
        Assert.Equal(["blockers"], block.InputKeys);
        var blockInput = Assert.Single(block.Inputs);
        Assert.Equal(("blockers", "blockers", false, InputVisibility.Public), (blockInput.Key, blockInput.Kind, blockInput.Required, blockInput.Visibility));
        Assert.Equal(["p2:battlefield:0:blocks:p1:battlefield:0", "p2:battlefield:0:blocks:p1:battlefield:1"], blockInput.Options.Select(static option => option.Id));

        game = AssertSuccess(ApplyLegal(game, "p2", "declare_blockers"));
        Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.BlockersDeclared && gameEvent.PlayerId == "p2");

        Assert.Equal(["assign_combat_damage"], LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", "assign_combat_damage"));

        Assert.Single(game.Events, static gameEvent => gameEvent.Type == GameEventTypes.CombatDamageAssigned);
        Assert.Equal(17, game.Players["p2"].Life);
        Assert.True(game.Players["p2"].HasLost);
        Assert.Equal(21, CommanderDamage(game, "p2", P1Commander));
    }

    [Fact]
    [Rule("509.1")]
    [Rule("510.2")]
    [Rule("704.5g")]
    public void CombatLegalActionsAcceptBatchBlockerAssignments()
    {
        var seats = ImmutableArray.Create(
            Seat("p1", Copies("blank", 8), battlefield: [Card("attacker-a", Creature(2, 2)), Card("attacker-b", Creature(2, 2))]),
            Seat("p2", battlefield: [Card("blocker-a", Creature(2, 2)), Card("blocker-b", Creature(2, 2))]),
            Seat("p3"),
            Seat("p4"));
        var game = TestGames.PassPriorityRound(TestGames.PassPriorityRound(AdvanceToPrecombatMain(Started("seed-legal-block", seats))));

        game = AssertSuccess(ApplyLegal(game, "p1", "declare_attackers", ("attackers", Attacks(("p1:battlefield:0", "p2"), ("p1:battlefield:1", "p2")))));
        game = AssertSuccess(ApplyLegal(game, "p2", "declare_blockers", ("blockers", Blocks(("p2:battlefield:0", "p1:battlefield:0"), ("p2:battlefield:1", "p1:battlefield:1")))));
        game = AssertSuccess(ApplyLegal(game, "p1", "assign_combat_damage"));

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Equal(["p1:battlefield:0", "p1:battlefield:1"], game.Players["p1"].Zones.Graveyard.Select(static card => card.Id).Order(StringComparer.Ordinal));
        Assert.Equal(["p2:battlefield:0", "p2:battlefield:1"], game.Players["p2"].Zones.Graveyard.Select(static card => card.Id).Order(StringComparer.Ordinal));
        Assert.Equal(40, game.Players["p2"].Life);
    }

    [Fact]
    [Rule("702.9b")]
    [Rule("702.17b")]
    public void FlyingAttackersNeedFlyingOrReachBlockers()
    {
        var game = Started("seed-flying");
        game = WithBattlefield(game, "p1", Card("flying-attacker", Creature(2, 2, "flying")));
        game = WithBattlefield(game, "p2", Card("ground-blocker", Creature(2, 2)), Card("reach-blocker", Creature(2, 2, "reach")));
        game = AssertSuccess(game.BeginCombat());
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));

        AssertFails(RulesErrorCodes.BlockerLacksFlyingOrReach, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"))));
        AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:1", "p1:battlefield:0"))));
        var options = Assert.Single(Assert.Single(RulesEngine.CombatDeclarationActions(game, "p2")).Inputs).Options;
        Assert.Equal(["p2:battlefield:1:blocks:p1:battlefield:0"], options.Select(static option => option.Id));
    }

    [Fact]
    [Rule("702.3b")]
    [Rule("702.20b")]
    [Rule("508.1f")]
    public void DefendersCannotAttackAndVigilantAttackersStayUntapped()
    {
        var game = Started("seed-vigilance");
        game = WithBattlefield(
            game,
            "p1",
            Card("defender", Creature(0, 4, "defender")),
            Card("vigilant-attacker", Creature(2, 2, "vigilance")),
            Card("ordinary-attacker", Creature(2, 2)));
        game = AssertSuccess(game.BeginCombat());

        AssertFails(RulesErrorCodes.DefenderCannotAttack, game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));

        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"), ("p1:battlefield:2", "p2"))));

        Assert.False(Battlefield(game, "p1", "p1:battlefield:1").Tapped);
        Assert.True(Battlefield(game, "p1", "p1:battlefield:2").Tapped);
        Assert.Equal(["p1:battlefield:1", "p1:battlefield:2"], game.Combat.AttackOrder);
        Assert.Equal(["p2"], game.Combat.RequiredBlockerPlayerIds);
    }

    [Fact]
    [Rule("510.1a")]
    [Rule("510.1b")]
    [Rule("903.10a")]
    [Rule("704.6c")]
    [Rule("800.4a")]
    public void UnblockedCommanderDamageCountsAndTwentyOneDamageLoses()
    {
        var game = InCombat("seed-combat");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        Assert.True(Battlefield(game, "p1", "p1:battlefield:0").Tapped);
        AssertFails(RulesErrorCodes.BlockersNotDeclared, game.AssignCombatDamage());
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(19, game.Players["p2"].Life);
        Assert.Equal(21, CommanderDamage(game, "p2", P1Commander));
        Assert.True(game.Players["p2"].HasLost);
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Empty(game.Players["p2"].Zones.Command);
        var loss = Assert.Single(Events(game, GameEventTypes.StateBasedActionApplied), static gameEvent => Detail(gameEvent, "action") == (RulesValue)"commander_damage_loss");
        Assert.Equal("p2", loss.PlayerId);
        Assert.Equal((RulesValue)P1Commander, Detail(loss, "commander_designation_id"));
        Assert.Equal(CombatPhase.Complete, game.Combat.Phase);
    }

    [Fact]
    [Rule("510.2")]
    [Rule("704.5g")]
    public void CreaturesKilledInCombatCarryTheCreatureThatDamagedThemAsTheirOrigin()
    {
        var game = InCombat("seed-cause-blocked");
        var attacker = Battlefield(game, "p1", "p1:battlefield:1");
        var blocker = Battlefield(game, "p2", "p2:battlefield:0");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks((attacker.Id, "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks((blocker.Id, attacker.Id))));

        game = AssertSuccess(game.AssignCombatDamage());

        var deaths = Events(game, GameEventTypes.StateBasedActionApplied);
        CauseAssert.Is(
            CauseAssert.StateBased(Assert.Single(deaths, gameEvent => gameEvent.ObjectId == blocker.Id).Cause),
            EventCauseKind.Combat,
            "p1",
            sourceObjectId: attacker.Id,
            sourceCardId: attacker.CardId);
        CauseAssert.Is(
            CauseAssert.StateBased(Assert.Single(deaths, gameEvent => gameEvent.ObjectId == attacker.Id).Cause),
            EventCauseKind.Combat,
            "p2",
            sourceObjectId: blocker.Id,
            sourceCardId: blocker.CardId);
        CauseAssert.Is(Assert.Single(Events(game, GameEventTypes.CombatDamageDealt)).Cause, EventCauseKind.Combat, "p1", sourceObjectId: attacker.Id, sourceCardId: attacker.CardId);
        CauseAssert.Is(Assert.Single(Events(game, GameEventTypes.CombatDamageAssigned)).Cause, EventCauseKind.Combat);
    }

    [Fact]
    [Rule("510.2")]
    [Rule("704.6c")]
    public void UnblockedCommanderDamageNamesTheCommanderOnTheDamageTheLifeLossAndTheLoss()
    {
        var game = InCombat("seed-cause-commander-damage");
        var commander = Battlefield(game, "p1", "p1:battlefield:0");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks((commander.Id, "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));

        game = AssertSuccess(game.AssignCombatDamage());

        CauseAssert.Is(Assert.Single(Events(game, GameEventTypes.CombatDamageDealt)).Cause, EventCauseKind.Combat, "p1", sourceObjectId: commander.Id, sourceCardId: commander.CardId);
        CauseAssert.Is(game.Players["p2"].LifeLossCause, EventCauseKind.Combat, "p1", sourceObjectId: commander.Id, sourceCardId: commander.CardId);
        var loss = Assert.Single(
            Events(game, GameEventTypes.StateBasedActionApplied),
            static gameEvent => Detail(gameEvent, "action") == (RulesValue)"commander_damage_loss");
        CauseAssert.Is(CauseAssert.StateBased(loss.Cause), EventCauseKind.Combat, "p1", sourceObjectId: commander.Id, sourceCardId: commander.CardId);
    }

    [Fact]
    [Rule("510.2")]
    [Rule("119.3")]
    public void AnUnblockedAttackerRecordsItsCombatDamageAndTheLifeLossBeforeItsCombatDamageEvent()
    {
        var game = InCombat("seed-damage-unblocked");
        var attacker = Battlefield(game, "p1", "p1:battlefield:1");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks((attacker.Id, "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));
        var before = game;

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(
            [
                GameEventTypes.DamageDealt, GameEventTypes.LifeLost, GameEventTypes.CombatDamageDealt, GameEventTypes.CombatDamageAssigned,
                GameEventTypes.StateBasedActionsChecked,
            ],
            EventAssert.TypesSince(game, before.Events.Count));
        var dealt = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.DamageDealt));
        EventAssert.DamagedPlayer(dealt, "p2", 2, combat: true);
        var lost = Assert.Single(EventAssert.Since(game, before.Events.Count, GameEventTypes.LifeLost));
        EventAssert.LifeChanged(lost, GameEventTypes.LifeLost, "p2", 2);
        Assert.All(
            [dealt.Cause, lost.Cause],
            cause => CauseAssert.Is(cause, EventCauseKind.Combat, "p1", sourceObjectId: attacker.Id, sourceCardId: attacker.CardId));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("510.1a")]
    public void AnAttackerWithNoPowerRecordsNoDamageOrLifeLoss()
    {
        var seats = ImmutableArray.Create(Seat("p1", battlefield: [Card("wall", Creature(0, 3))]), Seat("p2"), Seat("p3"), Seat("p4"));
        var game = InCombat("seed-damage-no-power", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));
        var before = game;

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(
            [GameEventTypes.CombatDamageDealt, GameEventTypes.CombatDamageAssigned, GameEventTypes.StateBasedActionsChecked],
            EventAssert.TypesSince(game, before.Events.Count));
        Assert.Equal(40, game.Players["p2"].Life);
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("510.2")]
    [Rule("704.5g")]
    public void CombatDeathsRecordEachDamageAndEachMoveWithTheirCauses()
    {
        var game = InCombat("seed-zone-combat-death");
        var attacker = Battlefield(game, "p1", "p1:battlefield:1");
        var blocker = Battlefield(game, "p2", "p2:battlefield:0");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks((attacker.Id, "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks((blocker.Id, attacker.Id))));
        var before = game;

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(
            [GameEventTypes.DamageDealt, GameEventTypes.DamageDealt, GameEventTypes.CombatDamageDealt, GameEventTypes.CombatDamageAssigned],
            EventAssert.TypesSince(game, before.Events.Count).Take(4));
        var damage = EventAssert.Since(game, before.Events.Count, GameEventTypes.DamageDealt);
        EventAssert.DamagedObject(damage[0], attacker.Id, attacker.CardId, "p1", 2, combat: true);
        CauseAssert.Is(damage[0].Cause, EventCauseKind.Combat, "p2", sourceObjectId: blocker.Id, sourceCardId: blocker.CardId);
        EventAssert.DamagedObject(damage[1], blocker.Id, blocker.CardId, "p2", 2, combat: true);
        CauseAssert.Is(damage[1].Cause, EventCauseKind.Combat, "p1", sourceObjectId: attacker.Id, sourceCardId: attacker.CardId);

        var attackerDied = EventAssert.ZoneChangeOf(game, attacker.Id, before.Events.Count);
        EventAssert.ZoneChanged(attackerDied, attacker.Id, attacker.CardId, "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.LethalDamage);
        Assert.Equal(damage[0].Cause, CauseAssert.StateBased(attackerDied.Cause));
        var blockerDied = EventAssert.ZoneChangeOf(game, blocker.Id, before.Events.Count);
        EventAssert.ZoneChanged(blockerDied, blocker.Id, blocker.CardId, "p2", "p2", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.LethalDamage);
        Assert.Equal(damage[1].Cause, CauseAssert.StateBased(blockerDied.Cause));
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("510.1c")]
    [Rule("510.1d")]
    [Rule("704.5g")]
    public void BlockersExchangeDamageAndLethalCreaturesGoToGraveyards()
    {
        var game = InCombat("seed-blocked");
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:1"))));

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.DoesNotContain(game.Players["p1"].Zones.Battlefield, static card => card.Id == "p1:battlefield:1");
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Contains(game.Players["p1"].Zones.Graveyard, static card => card.Id == "p1:battlefield:1");
        Assert.Contains(game.Players["p2"].Zones.Graveyard, static card => card.Id == "p2:battlefield:0");
        Assert.Equal(40, game.Players["p2"].Life);
        var dealt = Assert.Single(Events(game, GameEventTypes.CombatDamageDealt));
        Assert.Equal((RulesValue)"p2:battlefield:0", Detail(dealt, "blocker_id"));
        Assert.Equal((RulesValue)2L, Detail(dealt, "attacker_damage"));
        Assert.Equal((RulesValue)2L, Detail(dealt, "blocker_damage"));
    }

    [Fact]
    [Rule("510.2")]
    [Rule("903.10a")]
    public void CombatDamageStaysSimultaneousWhenCommanderDamageCausesALoss()
    {
        var seats = ImmutableArray.Create(
            Seat(
                "p1",
                battlefield: [Card("commander", Creature(21, 21), commanderDesignationId: P1Commander), Card("extra-attacker", Creature(2, 2))],
                commanders: [TestCards.Card("commander") with { CommanderDesignationId = P1Commander }]),
            Seat("p2", commanders: TestCards.Cards("tymna")),
            Seat("p3"),
            Seat("p4"));
        var game = InCombat("seed-simultaneous", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"), ("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(17, game.Players["p2"].Life);
        Assert.True(game.Players["p2"].HasLost);
        Assert.Equal(21, CommanderDamage(game, "p2", P1Commander));
    }

    [Fact]
    [Rule("510.2")]
    [Rule("704.3")]
    [Rule("704.5g")]
    public void BlockedPairsTradeSimultaneouslyEvenWhenOneDiesFirstInOrder()
    {
        // Combat damage is dealt at once (rule 510.2), so a creature that the first pair kills still deals its
        // damage in the second pair: both pairs trade.
        var seats = ImmutableArray.Create(
            Seat("p1", battlefield: [Card("attacker-a", Creature(3, 3)), Card("attacker-b", Creature(3, 1))]),
            Seat("p2", battlefield: [Card("blocker-a", Creature(3, 3)), Card("blocker-b", Creature(1, 1))]),
            Seat("p3"),
            Seat("p4"));
        var game = InCombat("seed-simultaneous-blocks", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"), ("p1:battlefield:1", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"), ("p2:battlefield:1", "p1:battlefield:1"))));

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Empty(game.Players["p2"].Zones.Battlefield);
        Assert.Single(Events(game, GameEventTypes.StateBasedActionsChecked));
    }

    [Fact]
    [Rule("510.1a")]
    public void NegativePowerDealsNoCombatDamage()
    {
        var seats = ImmutableArray.Create(Seat("p1", battlefield: [Card("weakling", Creature(-1, 3))]), Seat("p2"), Seat("p3"), Seat("p4"));
        var game = InCombat("seed-negative-power", seats);
        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));

        game = AssertSuccess(game.AssignCombatDamage());

        Assert.Equal(40, game.Players["p2"].Life);
        Assert.Equal((RulesValue)0L, Detail(Assert.Single(Events(game, GameEventTypes.CombatDamageDealt)), "damage"));
    }

    [Fact]
    [Rule("508.1b")]
    [Rule("509.1a")]
    public void CombatRejectsSelfAttacksAndMultipleBlockers()
    {
        var seats = ImmutableArray.Create(
            Seat("p1", battlefield: [Card("attacker", Creature(4, 4))], commanders: TestCards.Cards("niv")),
            Seat("p2", battlefield: [Card("blocker-a", Creature(1, 1)), Card("blocker-b", Creature(1, 1))], commanders: TestCards.Cards("tymna")),
            Seat("p3"),
            Seat("p4"));
        var game = InCombat("seed-combat-guards", seats);

        AssertFails(RulesErrorCodes.SelfAttack, game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p1"))));

        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));

        AssertFails(RulesErrorCodes.MultipleBlockersUnsupported, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"), ("p2:battlefield:1", "p1:battlefield:0"))));
        AssertFails(RulesErrorCodes.DuplicateBlocker, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:0"), ("p2:battlefield:0", "p1:battlefield:0"))));
    }

    [Fact]
    [Rule("302.6")]
    [Rule("508.1a")]
    [Rule("508.1b")]
    [Rule("509.1a")]
    public void DeclarationsCheckPhaseActorAndEveryRow()
    {
        var game = Started("seed-combat-errors");
        AssertFails(RulesErrorCodes.NotDeclaringAttackers, game.DeclareAttackers("p1", Attacks()));
        AssertFails(RulesErrorCodes.SetupPhaseOpen, TestGames.New("seed-combat-setup").BeginCombat());
        AssertFails(RulesErrorCodes.GameNotActive, (game with { Status = GameStatus.Finished }).BeginCombat());
        game = WithBattlefield(game, "p1", Card("sick", Creature(1, 1)), Card("tapped", Creature(1, 1)), Card("rock", Typed("Artifact")), Card("ready", Creature(1, 1)), Card("ready-2", Creature(1, 1)));
        game = EditBattlefield(game, "p1", "p1:battlefield:0", static card => card with { SummoningSick = true });
        game = EditBattlefield(game, "p1", "p1:battlefield:1", static card => card with { Tapped = true });
        game = WithPlayer(game, "p4", static player => player with { HasLost = true });
        game = AssertSuccess(game.BeginCombat());

        AssertFails(RulesErrorCodes.NotActivePlayer, game.DeclareAttackers("p2", Attacks()));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, game.DeclareAttackers("p1", RulesValue.List([(RulesValue)"p1:battlefield:3"])));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, game.DeclareAttackers("p1", (RulesValue)"p1:battlefield:3"));
        AssertFails(RulesErrorCodes.UnknownDefendingPlayer, game.DeclareAttackers("p1", Attacks(("p1:battlefield:3", "p9"))));
        AssertFails(RulesErrorCodes.DefendingPlayerLost, game.DeclareAttackers("p1", Attacks(("p1:battlefield:3", "p4"))));
        AssertFails(RulesErrorCodes.DuplicateAttacker, game.DeclareAttackers("p1", Attacks(("p1:battlefield:3", "p2"), ("p1:battlefield:3", "p3"))));
        AssertFails(RulesErrorCodes.ObjectNotOnBattlefield, game.DeclareAttackers("p1", Attacks(("p2:battlefield:0", "p2"))));
        AssertFails(RulesErrorCodes.SummoningSick, game.DeclareAttackers("p1", Attacks(("p1:battlefield:0", "p2"))));
        AssertFails(RulesErrorCodes.AttackerTapped, game.DeclareAttackers("p1", Attacks(("p1:battlefield:1", "p2"))));
        AssertFails(RulesErrorCodes.AttackerNotCreature, game.DeclareAttackers("p1", Attacks(("p1:battlefield:2", "p2"))));
        AssertFails(RulesErrorCodes.NotDeclaringBlockers, game.DeclareBlockers("p2", Blocks()));
        AssertFails(RulesErrorCodes.CombatDamageUnavailable, game.AssignCombatDamage());

        game = AssertSuccess(game.DeclareAttackers("p1", Attacks(("p1:battlefield:3", "p2"), ("p1:battlefield:4", "p3"))));

        Assert.Equal(["p2", "p3"], game.Combat.RequiredBlockerPlayerIds);
        AssertFails(RulesErrorCodes.NotDefendingPlayer, game.DeclareBlockers("p4", Blocks()));
        AssertFails(RulesErrorCodes.UnknownAttacker, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:2"))));
        AssertFails(RulesErrorCodes.NotDefendingPlayer, game.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:4"))));
        AssertFails(RulesErrorCodes.ObjectNotOnBattlefield, game.DeclareBlockers("p2", Blocks(("p1:battlefield:0", "p1:battlefield:3"))));
        var tappedBlocker = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Tapped = true });
        AssertFails(RulesErrorCodes.BlockerTapped, tappedBlocker.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:3"))));
        var artifactBlocker = EditBattlefield(game, "p2", "p2:battlefield:0", static card => card with { Characteristics = Typed("Artifact") });
        AssertFails(RulesErrorCodes.BlockerNotCreature, artifactBlocker.DeclareBlockers("p2", Blocks(("p2:battlefield:0", "p1:battlefield:3"))));

        game = AssertSuccess(game.DeclareBlockers("p2", Blocks()));

        AssertFails(RulesErrorCodes.BlockersAlreadyDeclared, game.DeclareBlockers("p2", Blocks()));
        AssertFails(RulesErrorCodes.BlockersNotDeclared, game.AssignCombatDamage());
    }
}
