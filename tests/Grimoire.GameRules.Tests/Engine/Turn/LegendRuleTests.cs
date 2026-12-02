using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Mana.ManaTestGames;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>
/// The legend rule: a player who controls two or more legendary permanents with the same name
/// keeps one, and the rest go to their owners' graveyards. The choice follows the other
/// state-based actions and any command-zone choice.
/// </summary>
public sealed class LegendRuleTests
{
    private const string KeepFirst = "keep_legendary_permanent:p1:battlefield:0";
    private const string KeepSecond = "keep_legendary_permanent:p1:battlefield:1";

    private static ObjectCharacteristics Legendary(long power = 2, long toughness = 2) =>
        TestCards.Creature(power, toughness) with { Supertypes = ["Legendary"], TypeLine = "Legendary Creature" };

    private static SeatCard Legend(string cardId, string? name = "Isamaru", ObjectCharacteristics? characteristics = null) =>
        TestCards.Card(cardId, name, characteristics ?? Legendary());

    private static GameAction Keep(string playerId, string objectId) => TestGames.Action(
        "keep_legendary_permanent:" + objectId,
        playerId,
        "keep_legendary_permanent",
        RulesValue.Map([("object_id", objectId)]));

    /// <summary>p1 controls the given permanents in its precombat main phase.</summary>
    private static GameState Battlefield(string seed, params ImmutableArray<SeatCard> cards) => WithBattlefield(MainPhase(seed: seed), "p1", cards);

    [Fact]
    [Rule("704.5j")]
    public void TwoCopiesOfferTheirControllerOneKeepActionEachAndNothingToAnyoneElse()
    {
        var game = Battlefield("seed-legend-choice", Legend("isamaru-a"), Legend("isamaru-b"));

        Assert.Equal([KeepFirst, KeepSecond], LegalActionIds(game, "p1"));
        Assert.Empty(LegalActionIds(game, "p2"));
        Assert.Empty(LegalActionIds(game, "p3"));
        Assert.Empty(LegalActionIds(game, "p4"));

        var action = RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1"))[1];
        Assert.Equal(("p1", "keep_legendary_permanent"), (action.PlayerId, action.Type));
        Assert.Equal(RulesValue.Map([("object_id", "p1:battlefield:1")]), action.Args);
        Assert.Empty(action.Inputs);
        AssertFails(RulesErrorCodes.EngineBoundActionArg, ApplyLegal(game, "p1", KeepSecond, ("object_id", "p1:battlefield:0")));
    }

    [Fact]
    [Rule("704.5j")]
    public void KeepingOneCopyPutsTheOtherIntoItsOwnersGraveyardAsAStateBasedAction()
    {
        var game = Battlefield("seed-legend-result", Legend("isamaru-a"), Legend("isamaru-b"));
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", KeepSecond));

        Assert.Equal(["isamaru-b"], game.Players["p1"].Zones.Battlefield.Select(static card => card.CardId));
        Assert.Equal(["isamaru-a"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
        Assert.Equal([GameEventTypes.ObjectZoneChanged, GameEventTypes.StateBasedActionApplied], EventAssert.TypesSince(game, before.Events.Count));
        var moved = EventAssert.ZoneChangeOf(game, "p1:battlefield:0", before.Events.Count);
        EventAssert.ZoneChanged(moved, "p1:battlefield:0", "isamaru-a", "p1", "p1", Zone.Battlefield, Zone.Graveyard, ZoneChangeReason.LegendRule);
        Assert.Null(CauseAssert.StateBased(moved.Cause));
        var applied = game.Events[^1];
        Assert.Equal(("p1", "p1:battlefield:0", (Zone?)Zone.Graveyard), (applied.PlayerId, applied.ObjectId, applied.Zone));
        Assert.Equal(RulesValue.Map([("action", "legend_rule"), ("card_id", "isamaru-a")]), applied.Details);
        Assert.Null(CauseAssert.StateBased(applied.Cause));
        StateDifference.AssertCovered(before, game);

        Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("704.5j")]
    public void WithThreeCopiesKeepingOnePutsBothOthersIntoTheGraveyardInObjectOrder()
    {
        var game = Battlefield("seed-legend-three", Legend("isamaru-a"), Legend("isamaru-b"), Legend("isamaru-c"));
        Assert.Equal([KeepFirst, KeepSecond, "keep_legendary_permanent:p1:battlefield:2"], LegalActionIds(game, "p1"));
        var before = game;

        game = AssertSuccess(ApplyLegal(game, "p1", KeepSecond));

        Assert.Equal(["isamaru-b"], game.Players["p1"].Zones.Battlefield.Select(static card => card.CardId));
        Assert.Equal(["isamaru-a", "isamaru-c"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
        Assert.Equal(
            [
                GameEventTypes.ObjectZoneChanged, GameEventTypes.ObjectZoneChanged,
                GameEventTypes.StateBasedActionApplied, GameEventTypes.StateBasedActionApplied,
            ],
            EventAssert.TypesSince(game, before.Events.Count));
        Assert.Equal(
            ["p1:battlefield:0", "p1:battlefield:2"],
            EventAssert.Since(game, before.Events.Count, GameEventTypes.StateBasedActionApplied).Select(static e => e.ObjectId));
        StateDifference.AssertCovered(before, game);
        Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("704.5j")]
    public void AnIndestructibleCopyIsNotKept()
    {
        var indestructible = Legendary() with { IsIndestructible = true, Effects = [new IndestructibleEffect()] };
        var game = Battlefield("seed-legend-indestructible", Legend("isamaru-a"), Legend("isamaru-b", characteristics: indestructible));

        game = AssertSuccess(ApplyLegal(game, "p1", KeepFirst));

        Assert.Equal(["isamaru-a"], game.Players["p1"].Zones.Battlefield.Select(static card => card.CardId));
        Assert.Equal(["isamaru-b"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
    }

    [Fact]
    [Rule("704.5j")]
    public void DifferentNamesDifferentControllersNamelessAndNonlegendaryDuplicatesMakeNoChoice()
    {
        var plain = TestCards.Creature(2, 2);
        var differentNames = Battlefield("seed-legend-names", Legend("isamaru"), Legend("lucrezia", "Princess Lucrezia"));
        var nonlegendary = Battlefield("seed-legend-plain", TestCards.Card("bear-a", "Grizzly Bears", plain), TestCards.Card("bear-b", "Grizzly Bears", plain));
        var nameless = Battlefield("seed-legend-nameless", Legend("nameless-a", null), Legend("nameless-b", null));
        var controllers = WithBattlefield(Battlefield("seed-legend-controllers", Legend("isamaru-a")), "p2", [Legend("isamaru-b")]);

        Assert.All(
            [differentNames, nonlegendary, nameless, controllers],
            static game =>
            {
                Assert.False(game.LegendRuleChoicePending);
                Assert.Contains("pass_priority", LegalActionIds(game, "p1"));
                var passed = AssertSuccess(RulesEngine.ApplyAction(game, Pass("p1")));
                Assert.Equal(
                    game.Players.Values.Sum(static player => player.Zones.Battlefield.Length),
                    passed.Players.Values.Sum(static player => player.Zones.Battlefield.Length));
                Assert.All(passed.Players.Values, static player => Assert.Empty(player.Zones.Graveyard));
            });
    }

    [Fact]
    [Rule("704.5j")]
    public void ANameFromTheCapabilityGroupsObjectsWithNoNameOfTheirOwn()
    {
        var capability = TestCards.CreatureCapability("isamaru-oracle", "Isamaru, Hound of Konda", "{W}", 2, 2);
        var characteristics = Legendary() with { Capability = capability };
        var game = Battlefield("seed-legend-capability-name", Legend("isamaru-a", null, characteristics), Legend("isamaru-b", null, characteristics));

        Assert.Equal([KeepFirst, KeepSecond], LegalActionIds(game, "p1"));
    }

    [Theory]
    [InlineData("p1", "pass_priority")]
    [InlineData("p1", "draw")]
    [InlineData("p1", "begin_combat")]
    [InlineData("p2", "assign_combat_damage")]
    [Rule("704.5j")]
    public void APendingChoiceRefusesEveryOtherActionAndLeavesTheStateUnchanged(string playerId, string type)
    {
        var game = Battlefield("seed-legend-gate", Legend("isamaru-a"), Legend("isamaru-b"));

        AssertFails(RulesErrorCodes.LegendRuleChoicePending, RulesEngine.ApplyAction(game, TestGames.Action(type, playerId, type)));
        AssertFails(RulesErrorCodes.IllegalActionId, ApplyLegal(game, "p1", "pass_priority"));
        Assert.True(game.LegendRuleChoicePending);
    }

    [Fact]
    [Rule("704.5j")]
    public void AKeepOutsideTheNextGroupOrByAnotherPlayerFails()
    {
        var game = Battlefield("seed-legend-forged", Legend("isamaru-a"), Legend("isamaru-b"), Legend("lucrezia", "Princess Lucrezia"));

        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p2", "p1:battlefield:0")));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p1", "p1:battlefield:2")));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p1", "p1:library:0")));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, RulesEngine.ApplyAction(game, TestGames.Action("keep", "p1", "keep_legendary_permanent")));
        AssertFails(
            RulesErrorCodes.UnexpectedActionArgs,
            RulesEngine.ApplyAction(
                game,
                TestGames.Action("keep", "p1", "keep_legendary_permanent", RulesValue.Map([("object_id", "p1:battlefield:0"), ("extra", 1L)]))));

        var settled = AssertSuccess(RulesEngine.ApplyAction(game, Keep("p1", "p1:battlefield:0")));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(settled, Keep("p1", "p1:battlefield:0")));
    }

    [Fact]
    [Rule("704.5j")]
    [Rule("903.9a")]
    public void APendingCommandZoneChoiceComesFirst()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-legend-commander-first"), "p1", Zone.Command);
        game = WithBattlefield(
            game,
            "p1",
            [
                new SeatCard { CardId = "niv", CommanderDesignationId = "p1:commander:0", Characteristics = TestCards.Creature(2, 2) },
                Legend("isamaru-a"),
                Legend("isamaru-b"),
            ]);
        game = EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "niv" ? card with { Damage = 2 } : card);

        game = game.CheckStateBasedActions();

        Assert.True(game.LegendRuleChoicePending);
        Assert.Equal(
            ["choose_commander_zone:p1:battlefield:0:command", "choose_commander_zone:p1:battlefield:0:graveyard"],
            LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.CommanderZoneChoicePending, RulesEngine.ApplyAction(game, Keep("p1", "p1:battlefield:1")));

        game = AssertSuccess(ApplyLegal(game, "p1", "choose_commander_zone:p1:battlefield:0:command"));

        Assert.Equal(["keep_legendary_permanent:p1:battlefield:1", "keep_legendary_permanent:p1:battlefield:2"], LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("704.5j")]
    [Rule("903.9a")]
    public void ACommanderPutIntoTheGraveyardByTheRuleOffersTheCommandZoneChoice()
    {
        var game = TestGames.WithZone(MainPhase(seed: "seed-legend-commander"), "p1", Zone.Command);
        game = WithBattlefield(
            game,
            "p1",
            [
                new SeatCard { CardId = "isamaru-commander", Name = "Isamaru", CommanderDesignationId = "p1:commander:0", Characteristics = Legendary() },
                Legend("isamaru-copy"),
            ]);

        game = AssertSuccess(ApplyLegal(game, "p1", KeepSecond));

        Assert.Equal("isamaru-commander", Assert.Single(game.Players["p1"].Zones.Graveyard).CardId);
        var choice = Assert.Single(game.Commander.ZoneChoices);
        Assert.Equal(("p1:battlefield:0", "p1", "p1:commander:0"), (choice.ObjectId, choice.OwnerId, choice.CommanderDesignationId));
        Assert.Equal(
            ["choose_commander_zone:p1:battlefield:0:command", "choose_commander_zone:p1:battlefield:0:graveyard"],
            LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", "choose_commander_zone:p1:battlefield:0:command"));
        Assert.Equal("isamaru-commander", Assert.Single(game.Players["p1"].Zones.Command).CardId);
    }

    [Fact]
    [Rule("704.5j")]
    [Rule("704.5g")]
    public void LethalDamageIsAppliedBeforeTheChoiceSoADyingCopyIsNeverOffered()
    {
        var game = Battlefield("seed-legend-lethal-first", Legend("isamaru-a"), Legend("isamaru-b"), Legend("isamaru-c"));
        game = EditZone(game, "p1", Zone.Battlefield, static card => card.CardId == "isamaru-a" ? card with { Damage = 2 } : card);

        game = game.CheckStateBasedActions();

        Assert.Equal(["isamaru-a"], game.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
        Assert.Equal([KeepSecond, "keep_legendary_permanent:p1:battlefield:2"], LegalActionIds(game, "p1"));

        var lone = Battlefield("seed-legend-lethal-lone", Legend("isamaru-a"), Legend("isamaru-b"));
        lone = EditZone(lone, "p1", Zone.Battlefield, static card => card.CardId == "isamaru-a" ? card with { Damage = 2 } : card);
        lone = lone.CheckStateBasedActions();
        Assert.False(lone.LegendRuleChoicePending);
        Assert.Contains("pass_priority", LegalActionIds(lone, "p1"));
    }

    [Fact]
    [Rule("704.5j")]
    public void SetupIsNotGatedAndTheChoiceArrivesWhenSetupCloses()
    {
        var seats = TestGames.Seats.SetItem(0, TestGames.Seats[0] with { Battlefield = [Legend("isamaru-a"), Legend("isamaru-b")] });
        var game = TestGames.New("seed-legend-setup", seats);

        Assert.False(game.LegendRuleChoicePending);
        Assert.Contains("keep_hand", LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p1", "p1:battlefield:0")));

        game = KeepHands(game, "p1", "p2", "p3", "p4");

        Assert.True(game.LegendRuleChoicePending);
        Assert.Equal([KeepFirst, KeepSecond], LegalActionIds(game, "p1"));
    }

    [Fact]
    [Rule("704.5j")]
    [Rule("101.4")]
    public void GroupsComeInApnapOrderOfTheirControllerThenByName()
    {
        var game = AtStep(MainPhase(seed: "seed-legend-order"), TurnPhase.Main, TurnStep.PrecombatMain, "p2");
        game = WithBattlefield(game, "p1", [Legend("isamaru-a"), Legend("isamaru-b")]);
        game = WithBattlefield(
            game,
            "p2",
            [Legend("sundial-a", "Sundial of the Infinite"), Legend("lucrezia-a", "Princess Lucrezia"), Legend("sundial-b", "Sundial of the Infinite"), Legend("lucrezia-b", "Princess Lucrezia")]);

        // The active player p2 goes first, and "Princess Lucrezia" sorts before "Sundial of the Infinite".
        Assert.Empty(LegalActionIds(game, "p1"));
        Assert.Equal(["keep_legendary_permanent:p2:battlefield:1", "keep_legendary_permanent:p2:battlefield:3"], LegalActionIds(game, "p2"));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p1", "p1:battlefield:0")));
        AssertFails(RulesErrorCodes.LegendRuleChoiceNotPending, RulesEngine.ApplyAction(game, Keep("p2", "p2:battlefield:0")));

        game = AssertSuccess(ApplyLegal(game, "p2", "keep_legendary_permanent:p2:battlefield:3"));
        Assert.Equal(["keep_legendary_permanent:p2:battlefield:0", "keep_legendary_permanent:p2:battlefield:2"], LegalActionIds(game, "p2"));

        game = AssertSuccess(ApplyLegal(game, "p2", "keep_legendary_permanent:p2:battlefield:0"));
        Assert.Empty(LegalActionIds(game, "p2"));
        Assert.Equal([KeepFirst, KeepSecond], LegalActionIds(game, "p1"));

        game = AssertSuccess(ApplyLegal(game, "p1", KeepFirst));
        Assert.False(game.LegendRuleChoicePending);
        Assert.Contains("pass_priority", LegalActionIds(game, "p2"));
    }

    [Fact]
    [Rule("704.5j")]
    public void AReplayedChoiceReachesTheSameState()
    {
        var seats = TestGames.Seats.SetItem(0, TestGames.Seats[0] with { Battlefield = [Legend("isamaru-a"), Legend("isamaru-b")] });
        var start = TestGames.New("seed-legend-replay", seats);
        ImmutableArray<GameAction> actions =
        [
            TestGames.Action("keep_hand", "p1", "keep_hand"),
            TestGames.Action("keep_hand", "p2", "keep_hand"),
            TestGames.Action("keep_hand", "p3", "keep_hand"),
            TestGames.Action("keep_hand", "p4", "keep_hand"),
            Keep("p1", "p1:battlefield:1"),
        ];

        var played = TestGames.ApplyAll(start, actions);
        var replay = RulesEngine.ReplayFromGame(start, actions);
        var first = AssertSuccess(RulesEngine.Replay(replay, TestGames.Bundle));
        var second = AssertSuccess(RulesEngine.Replay(replay, TestGames.Bundle));

        Assert.Equal(played.StateHash, first.StateHash);
        Assert.Equal(first.StateHash, second.StateHash);
        Assert.Equal(TestGames.Canonical(first), TestGames.Canonical(second));
        Assert.Equal(["isamaru-a"], first.Players["p1"].Zones.Graveyard.Select(static card => card.CardId));
    }
}
