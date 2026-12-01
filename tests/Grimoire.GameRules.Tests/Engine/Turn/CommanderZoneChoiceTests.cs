using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>
/// The command-zone choice after a commander dies to a state-based action (rule 903.9a): the dead
/// commander goes to the graveyard, and its owner returns it or leaves it before anyone else acts.
/// </summary>
public sealed class CommanderZoneChoiceTests
{
    private const string Designation = "p1:commander:0";
    private const string ReturnNiv = "choose_commander_zone:p1:battlefield:0:command";
    private const string LeaveNiv = "choose_commander_zone:p1:battlefield:0:graveyard";

    private static SeatCard Commander(string cardId, string designation) => new()
    {
        CardId = cardId,
        CommanderDesignationId = designation,
        Characteristics = TestCards.Creature(2, 2) with { IsCastable = true, ManaCost = "{2}" },
    };

    /// <summary>p1's commander niv on the battlefield, damaged and tapped, in p1's precombat main phase.</summary>
    private static GameState DamagedCommander(string seed)
    {
        var game = TestGames.WithZone(MainPhase(seed: seed), "p1", Zone.Command);
        return WithBattlefield(game, "p1", [Commander("niv", Designation)], static card => card with { Damage = 2, Tapped = true });
    }

    private static GameAction Choice(string playerId, string objectId, string destination) => TestGames.Action(
        $"choose_commander_zone:{objectId}:{destination}",
        playerId,
        "choose_commander_zone",
        RulesValue.Map([("destination", destination), ("object_id", objectId)]));

    [Fact]
    [Rule("903.9a")]
    [Rule("704.5a")]
    [Rule("704.5g")]
    public void ADyingCommanderGoesToTheGraveyardAndOffersOnlyItsOwnerTheChoice()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-commander-sba"));
        game = WithBattlefield(
            game,
            "p1",
            [
                new SeatCard { CardId = "niv", CommanderDesignationId = Designation, Characteristics = TestCards.Creature(2, 2) },
                TestCards.Card("damaged-creature", characteristics: TestCards.Creature(2, 2)),
            ],
            static card => card with { Damage = 2 });
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });
        var eventCount = game.Events.Count;

        game = game.CheckStateBasedActions();

        Assert.Equal(
            [
                GameEventTypes.ObjectZoneChanged, GameEventTypes.ObjectZoneChanged, GameEventTypes.StateBasedActionApplied,
                GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionsChecked,
            ],
            game.Events.Skip(eventCount).Select(static e => e.Type));
        Assert.DoesNotContain(game.Events, static e => e.Type == "state_based_action_deferred");
        Assert.Empty(game.Players["p1"].Zones.Battlefield);
        Assert.Equal(["niv", "damaged-creature"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
        Assert.True(game.Players["p2"].HasLost);
        var choice = Assert.Single(game.Commander.ZoneChoices);
        Assert.Equal(("p1:battlefield:0", "p1", Designation), (choice.ObjectId, choice.OwnerId, choice.CommanderDesignationId));

        Assert.Equal([ReturnNiv, LeaveNiv], LegalActionIds(game, "p1"));
        Assert.Empty(LegalActionIds(game, "p3"));
        Assert.Empty(LegalActionIds(game, "p4"));

        // The choice is part of the state, so the hash moves with it.
        Assert.NotEqual(game.StateHash, (game with { Commander = game.Commander with { ZoneChoices = [] } }).StateHash);
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("903.8")]
    [Rule("601.2f")]
    [Rule("400.7")]
    public void ReturningTheCommanderClearsItsDamageAndLetsItBeCastAgainWithTax()
    {
        var game = DamagedCommander("seed-commander-return");
        game = game with
        {
            Commander = game.Commander with { Tax = game.Commander.Tax.SetItem(Designation, 2), Casts = game.Commander.Casts.SetItem(Designation, 1) },
        };
        game = game.CheckStateBasedActions();
        var eventCount = game.Events.Count;

        game = AssertSuccess(ApplyLegal(game, "p1", ReturnNiv));

        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Empty(game.Players["p1"].Zones.Graveyard);
        var returned = Assert.Single(game.Players["p1"].Zones.Command);
        Assert.Equal(
            ("p1:battlefield:0", "niv", Zone.Command, "p1", 0L, false, false),
            (returned.Id, returned.CardId, returned.Zone, returned.ControllerId, returned.Damage, returned.Tapped, returned.SummoningSick));
        Assert.Equal([GameEventTypes.ObjectZoneChanged, GameEventTypes.CommanderZoneChosen], game.Events.Skip(eventCount).Select(static e => e.Type));
        var chosen = game.Events[^1];
        Assert.Equal((GameEventTypes.CommanderZoneChosen, "p1", "p1:battlefield:0", Zone.Command), (chosen.Type, chosen.PlayerId, chosen.ObjectId, chosen.Zone));
        Assert.Equal(
            RulesValue.Map([("card_id", "niv"), ("commander_designation_id", Designation), ("destination", "command")]),
            chosen.Details);
        Assert.Equal((2L, 1L), (game.Commander.Tax[Designation], game.Commander.Casts[Designation]));

        // The tax carries on: the printed {2} plus 2 tax.
        game = WithPool(game, "p1", new ManaPool { Colorless = 3 });
        Assert.DoesNotContain("cast_commander:p1:battlefield:0", LegalActionIds(game, "p1"));
        game = WithPool(game, "p1", new ManaPool { Colorless = 4 });
        game = AssertSuccess(ApplyLegal(game, "p1", "cast_commander:p1:battlefield:0"));
        Assert.Equal((4L, 2L), (game.Commander.Tax[Designation], game.Commander.Casts[Designation]));
    }

    [Fact]
    [Rule("903.9a")]
    public void LeavingTheCommanderInTheGraveyardKeepsItThereAndPlayResumes()
    {
        var game = DamagedCommander("seed-commander-leave").CheckStateBasedActions();
        var eventCount = game.Events.Count;

        game = AssertSuccess(ApplyLegal(game, "p1", LeaveNiv));

        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Empty(game.Players["p1"].Zones.Command);
        Assert.Equal("niv", Assert.Single(game.Players["p1"].Zones.Graveyard).CardId);
        var chosen = Assert.Single(game.Events.Skip(eventCount));
        Assert.Equal((GameEventTypes.CommanderZoneChosen, Zone.Graveyard), (chosen.Type, chosen.Zone));
        Assert.Equal((RulesValue)"graveyard", chosen.Details.Entries["destination"]);
        Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("903.9a")]
    public void ReturningADeadCommanderRecordsItsMoveWithAPlayerActionCauseBeforeTheChoice()
    {
        var game = DamagedCommander("seed-zone-commander-return").CheckStateBasedActions();
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", ReturnNiv));

        Assert.Equal([GameEventTypes.ObjectZoneChanged, GameEventTypes.CommanderZoneChosen], EventAssert.TypesSince(game, before.Events.Count));
        var returned = EventAssert.ZoneChangeOf(game, "p1:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(returned, "p1:battlefield:0", "niv", "p1", "p1", Zone.Graveyard, Zone.Command, ZoneChangeReason.ReturnedToCommandZone);
        CauseAssert.Is(returned.Cause, EventCauseKind.PlayerAction, "p1", sourceObjectId: "p1:battlefield:0", sourceCardId: "niv");
        StateDifference.AssertCovered(before, game);
    }

    [Fact]
    [Rule("903.9a")]
    public void LeavingADeadCommanderInTheGraveyardRecordsNoZoneChange()
    {
        var game = DamagedCommander("seed-zone-commander-leave").CheckStateBasedActions();
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", LeaveNiv));

        Assert.Equal([GameEventTypes.CommanderZoneChosen], EventAssert.TypesSince(game, before.Events.Count));
        StateDifference.AssertCovered(before, game);
    }

    [Theory]
    [InlineData("p1", "pass_priority")]
    [InlineData("p1", "draw")]
    [InlineData("p2", "assign_combat_damage")]
    [InlineData("p1", "begin_combat")]
    [Rule("903.9a")]
    [Rule("704.3")]
    public void APendingChoiceBlocksEveryOtherAction(string playerId, string type)
    {
        var game = DamagedCommander("seed-commander-gate").CheckStateBasedActions();

        AssertFails(RulesErrorCodes.CommanderZoneChoicePending, RulesEngine.ApplyAction(game, TestGames.Action(type, playerId, type)));
        AssertFails(RulesErrorCodes.IllegalActionId, ApplyLegal(game, "p1", "pass_priority"));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("101.4")]
    public void ChoicesComeInApnapOrderThenInTheOrderTheCommandersDied()
    {
        var seats = TestGames.SeatsWithLibraries();
        var game = AtStep(TestGames.CompleteSetup(TestGames.New("seed-commander-order", seats)), TurnPhase.Main, TurnStep.PrecombatMain, "p2");
        game = TestGames.WithZone(TestGames.WithZone(game, "p1", Zone.Command), "p2", Zone.Command);
        game = WithBattlefield(game, "p1", [Commander("niv", Designation), Commander("partner", "p1:commander:1")], static card => card with { Damage = 2 });
        game = WithBattlefield(game, "p2", [Commander("tymna", "p2:commander:0")], static card => card with { Damage = 2 });

        game = game.CheckStateBasedActions();

        // The deaths ran in turn order (p1 first), but the active player p2 chooses first.
        Assert.Equal(["p1:battlefield:0", "p1:battlefield:1", "p2:battlefield:0"], game.Commander.ZoneChoices.Select(static choice => choice.ObjectId));
        Assert.Empty(LegalActionIds(game, "p1"));
        Assert.Equal(
            ["choose_commander_zone:p2:battlefield:0:command", "choose_commander_zone:p2:battlefield:0:graveyard"],
            LegalActionIds(game, "p2"));
        AssertFails(RulesErrorCodes.CommanderZoneChoiceNotPending, RulesEngine.ApplyAction(game, Choice("p1", "p1:battlefield:0", "command")));

        game = AssertSuccess(ApplyLegal(game, "p2", "choose_commander_zone:p2:battlefield:0:command"));
        Assert.Empty(LegalActionIds(game, "p2"));
        Assert.Equal([ReturnNiv, LeaveNiv], LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", LeaveNiv));
        Assert.Equal(
            ["choose_commander_zone:p1:battlefield:1:command", "choose_commander_zone:p1:battlefield:1:graveyard"],
            LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", "choose_commander_zone:p1:battlefield:1:command"));
        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Equal(["partner"], game.Players["p1"].Zones.Command.Select(static card => card.CardId));
        Assert.Equal(["tymna"], game.Players["p2"].Zones.Command.Select(static card => card.CardId));
        Assert.Contains("pass_priority", LegalActionIds(game, "p2"));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("704.5a")]
    [Rule("800.4a")]
    public void AnOwnerWhoLosesInTheSamePassLeavesNoChoice()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-commander-owner-lost"), "p2", Zone.Command);
        game = WithBattlefield(game, "p2", [Commander("tymna", "p2:commander:0")], static card => card with { Damage = 2 });
        game = WithPlayer(game, "p2", static player => player with { Life = 0 });

        game = game.CheckStateBasedActions();

        Assert.True(game.Players["p2"].HasLost);
        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("800.4a")]
    public void AnOwnerWhoLosesLaterDropsTheirPendingChoice()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-commander-owner-conceded"), "p2", Zone.Command);
        game = WithBattlefield(game, "p2", [Commander("tymna", "p2:commander:0")], static card => card with { Damage = 2 });
        game = game.CheckStateBasedActions();
        Assert.Single(game.Commander.ZoneChoices);

        game = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));

        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("903.9a")]
    [Rule("704.5a")]
    [Rule("104.2a")]
    public void AFinishedGameHoldsNoChoice()
    {
        var game = DamagedCommander("seed-commander-finished");
        game = WithPlayer(WithPlayer(WithPlayer(game, "p2", static player => player with { Life = 0 }), "p3", static player => player with { Life = 0 }), "p4", static player => player with { Life = 0 });

        game = game.CheckStateBasedActions();

        Assert.Equal(GameStatus.Finished, game.Status);
        Assert.Empty(game.Commander.ZoneChoices);
        Assert.Equal("niv", Assert.Single(game.Players["p1"].Zones.Graveyard).CardId);
        Assert.Empty(LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.GameNotActive, RulesEngine.ApplyAction(game, Choice("p1", "p1:battlefield:0", "command")));
    }

    [Fact]
    [Rule("903.9a")]
    public void AForgedChoiceFails()
    {
        var pending = DamagedCommander("seed-commander-forged").CheckStateBasedActions();

        AssertFails(RulesErrorCodes.CommanderZoneChoiceNotPending, RulesEngine.ApplyAction(pending, Choice("p2", "p1:battlefield:0", "command")));
        AssertFails(RulesErrorCodes.CommanderZoneChoiceNotPending, RulesEngine.ApplyAction(pending, Choice("p1", "p1:library:0", "command")));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, RulesEngine.ApplyAction(pending, Choice("p1", "p1:battlefield:0", "exile")));

        // A choice whose commander left the graveyard by other means cannot be made.
        var moved = WithPlayer(pending, "p1", static player => player with { Zones = player.Zones with { Graveyard = [] } });
        AssertFails(RulesErrorCodes.CommanderZoneChoiceNotPending, RulesEngine.ApplyAction(moved, Choice("p1", "p1:battlefield:0", "command")));

        var settled = AssertSuccess(ApplyLegal(pending, "p1", ReturnNiv));
        AssertFails(RulesErrorCodes.CommanderZoneChoiceNotPending, RulesEngine.ApplyAction(settled, Choice("p1", "p1:battlefield:0", "command")));
    }
}
