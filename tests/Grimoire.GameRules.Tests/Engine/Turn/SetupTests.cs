using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>Commander setup: mulligan declarations in turn order, free mulligans, bottoming, and closing setup.</summary>
public sealed class SetupTests
{
    [Fact]
    [Rule("103.5")]
    public void OnlyTheNextDeclarerMayKeepOrMulliganDuringSetup()
    {
        var game = TestGames.New("seed-setup");

        Assert.Equal(["keep_hand", "mulligan"], LegalActionIds(game, "p1"));
        Assert.Empty(LegalActionIds(game, "p2"));
        AssertFails(RulesErrorCodes.SetupDeclarationOutOfOrder, RulesEngine.ApplyAction(game, TestGames.Action("keep_hand", "p2", "keep_hand")));
    }

    [Fact]
    [Rule("103.5")]
    [Rule("103.5c")]
    [Rule("903.8")]
    public void CommanderMulligansBottomingAndTaxAreDeterministic()
    {
        var game = TestGames.New("seed-mulligan");
        ImmutableArray<string> originalHandIds = [.. game.Players["p1"].Zones.Hand.Select(static card => card.Id)];

        AssertFails(RulesErrorCodes.SetupPhaseOpen, RulesEngine.ApplyAction(game, Pass("p1")));

        game = TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan"));
        Assert.Equal(MulliganDeclaration.Mulligan, game.Setup.MulliganDeclarations["p1"]);
        Assert.Equal((GameEventTypes.MulliganDeclared, "p1"), (game.Events[^1].Type, game.Events[^1].PlayerId));
        Assert.Equal(0, game.Setup.MulligansTaken["p1"]);
        Assert.Equal(originalHandIds, game.Players["p1"].Zones.Hand.Select(static card => card.Id));
        Assert.Empty(LegalActionIds(game, "p1"));
        Assert.Equal(["keep_hand", "mulligan"], LegalActionIds(game, "p2"));

        game = KeepHands(game, "p2", "p3", "p4");
        Assert.Equal(1, game.Setup.MulligansTaken["p1"]);
        Assert.Equal(0, game.Setup.BottomCounts["p1"]);
        Assert.Equal(7, game.Players["p1"].Zones.Hand.Length);
        Assert.NotEqual(originalHandIds, game.Players["p1"].Zones.Hand.Select(static card => card.Id));
        Assert.Equal(["keep_hand", "mulligan"], LegalActionIds(game, "p1"));

        game = TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan"));
        Assert.Equal(2, game.Setup.MulligansTaken["p1"]);
        Assert.Equal(1, game.Setup.BottomCounts["p1"]);

        var bottom = Assert.Single(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")));
        Assert.Equal("bottom_hand", bottom.Id);
        Assert.Equal(["object_ids"], bottom.InputKeys);
        var input = Assert.Single(bottom.Inputs);
        Assert.Equal(("object_ids", "object_ids", 1L, 1L, InputVisibility.Controller), (input.Key, input.Kind, input.Min, input.Max, input.Visibility));

        var bottomObject = game.Players["p1"].Zones.Hand[0];
        AssertFails(RulesErrorCodes.DuplicateBottomCards, ApplyLegal(game, "p1", "bottom_hand", ("object_ids", TextList(bottomObject.Id, bottomObject.Id))));
        AssertFails(RulesErrorCodes.ObjectNotInHand, ApplyLegal(game, "p1", "bottom_hand", ("object_ids", TextList("missing-object"))));
        AssertFails(
            RulesErrorCodes.DuplicateBottomCards,
            RulesEngine.ApplyAction(game, TestGames.Action("bottom_hand", "p1", "bottom_hand", RulesValue.Map([("object_ids", TextList(bottomObject.Id, bottomObject.Id))]))));

        game = AssertSuccess(ApplyLegal(game, "p1", "bottom_hand", ("object_ids", TextList(bottomObject.Id))));
        Assert.Equal(6, game.Players["p1"].Zones.Hand.Length);
        Assert.Equal((GameEventTypes.OpeningHandBottomed, "p1"), (game.Events[^1].Type, game.Events[^1].PlayerId));
        Assert.Equal(bottomObject.Id, game.Players["p1"].Zones.Library[^1].Id);

        AssertFails(
            RulesErrorCodes.OpeningHandBottomingNotPending,
            RulesEngine.ApplyAction(game, TestGames.Action("bottom_hand", "p1", "bottom_hand", RulesValue.Map([("object_ids", TextList(game.Players["p1"].Zones.Hand[0].Id))]))));

        game = KeepHands(game, "p1");
        Assert.Equal(SetupPhase.Complete, game.Setup.Phase);

        var designationId = game.Players["p1"].Zones.Command[0].CommanderDesignationId!;
        game = AssertSuccess(game.IncrementCommanderTax(designationId, EventCause.Cost("p1", game.Players["p1"].Zones.Command[0], null)));
        Assert.Equal(2, game.Commander.Tax[designationId]);
    }

    [Fact]
    [Rule("103.5")]
    public void SetupClosesAfterEveryPlayerKeeps()
    {
        var game = KeepHands(TestGames.New("seed-setup-complete"), "p1", "p2", "p3", "p4");

        Assert.Equal(SetupPhase.Complete, game.Setup.Phase);
        Assert.Equal(["p1", "p2", "p3", "p4"], game.Setup.KeptPlayerIds);
        Assert.Empty(game.Setup.MulliganDeclarations);
        Assert.Equal([GameEventTypes.OpeningHandKept, GameEventTypes.OpeningHandKept, GameEventTypes.OpeningHandKept, GameEventTypes.OpeningHandKept], game.Events.Skip(1).Select(static e => e.Type));
    }

    [Fact]
    [Rule("104.5")]
    public void SetupRejectsDuplicatePlayersAndKeepsByLostPlayers()
    {
        ImmutableArray<Seat> duplicatePlayers =
            [new() { PlayerId = "p1" }, new() { PlayerId = "p1" }, new() { PlayerId = "p3" }, new() { PlayerId = "p4" }];
        AssertFails(RulesErrorCodes.DuplicatePlayerId, RulesEngine.NewGame(TestGames.Bundle, Format.Commander, duplicatePlayers, "seed-duplicate"));

        ImmutableArray<Seat> duplicateDesignations =
        [
            new() { PlayerId = "p1", Commanders = [new SeatCard { CardId = "niv", CommanderDesignationId = "same" }] },
            new() { PlayerId = "p2", Commanders = [new SeatCard { CardId = "tymna", CommanderDesignationId = "same" }] },
            new() { PlayerId = "p3" },
            new() { PlayerId = "p4" },
        ];
        AssertFails(
            RulesErrorCodes.DuplicateCommanderDesignationId,
            RulesEngine.NewGame(TestGames.Bundle, Format.Commander, duplicateDesignations, "seed-duplicate-commanders"));

        var implicitGame = TestGames.New("seed-implicit", [new Seat(), new Seat(), new Seat(), new Seat()]);
        Assert.Equal(["p1", "p2", "p3", "p4"], implicitGame.Setup.MulligansTaken.Keys);

        var lost = WithPlayer(implicitGame, "p1", static player => player with { HasLost = true });
        AssertFails(RulesErrorCodes.PlayerLost, RulesEngine.ApplyAction(lost, TestGames.Action("keep_hand", "p1", "keep_hand")));
    }

    [Fact]
    [Rule("103.5")]
    public void MulligansStopBeforeAZeroCardOpeningHand()
    {
        var game = TestGames.New("seed-mulligan-floor");
        game = game with { Setup = game.Setup with { MulligansTaken = game.Setup.MulligansTaken.SetItem("p1", 7) } };

        Assert.Equal(["keep_hand"], LegalActionIds(game, "p1"));
        AssertFails(RulesErrorCodes.MulliganLimitReached, RulesEngine.ApplyAction(game, TestGames.Action("mulligan", "p1", "mulligan")));
    }

    [Fact]
    [Rule("103.5")]
    [Rule("103.5c")]
    public void AMulliganReturnsTheHandAsLibraryCardsAndDrawsANewHandBySeed()
    {
        var game = TestGames.New("seed-mulligan-zones");
        game = KeepHands(TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan")), "p2", "p3", "p4");
        var again = KeepHands(TestGames.ApplyAll(TestGames.New("seed-mulligan-zones"), TestGames.Action("mulligan", "p1", "mulligan")), "p2", "p3", "p4");

        var zones = game.Players["p1"].Zones;
        Assert.All(zones.Library, static card => Assert.Equal(Zone.Library, card.Zone));
        Assert.All(zones.Hand, static card => Assert.Equal(Zone.Hand, card.Zone));
        Assert.Equal(10, zones.Library.Length + zones.Hand.Length);
        Assert.Equal(game.StateHash, again.StateHash);

        var taken = Assert.Single(game.Events, static e => e.Type == GameEventTypes.MulliganTaken);
        Assert.Equal(RulesValue.Map([("mulligans_taken", 1L), ("bottom_count", 0L)]), taken.Details);
    }

    [Fact]
    [Rule("103.5")]
    public void BottomingIsOfferedOnlyToPlayersWhoOweCardsAndChecksItsInput()
    {
        var game = TestGames.New("seed-bottom");
        game = KeepHands(TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan")), "p2", "p3", "p4");
        game = TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan"));

        Assert.Equal(["p1"], game.Setup.WaitingBottomPlayerIds);
        Assert.Empty(LegalActionIds(game, "p2"));
        var bottom = Assert.Single(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")));
        Assert.Equal(RulesValue.Map([("required_count", 1L)]), bottom.Args);
        Assert.Equal(
            game.Players["p1"].Zones.Hand.Select(static card => card.Id).Order(StringComparer.Ordinal),
            bottom.Inputs[0].Options.Select(static option => option.Id));

        AssertFails(RulesErrorCodes.OpeningHandBottomingPending, RulesEngine.ApplyAction(game, TestGames.Action("keep_hand", "p1", "keep_hand")));
        AssertFails(RulesErrorCodes.InvalidBottomCount, ApplyLegal(game, "p1", "bottom_hand", ("object_ids", TextList())));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", "bottom_hand", ("object_ids", "p1:hand:0")));
        AssertFails(
            RulesErrorCodes.OpeningHandBottomingNotPending,
            RulesEngine.ApplyAction(game, TestGames.Action("bottom_hand", "p2", "bottom_hand", RulesValue.Map([("object_ids", TextList())]))));
    }
}
