using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Engine.Turn.TurnTestGames;

namespace Grimoire.GameRules.Tests.Engine.Turn;

/// <summary>The untrusted boundary: viewer, state hash, legal-action membership, and caller arguments, in that order.</summary>
public sealed class BoundaryTests
{
    [Fact]
    [Rule("103.5")]
    public void ApplyLegalActionAcceptsOnlyTheSeatViewersCurrentActionIds()
    {
        var game = TestGames.New("seed-safe-action");

        AssertFails(RulesErrorCodes.UnauthorizedViewer, RulesEngine.ApplyLegalAction(game, "p1", Viewer.Seat("p2"), "keep_hand", game.StateHash));
        AssertFails(RulesErrorCodes.IllegalActionId, RulesEngine.ApplyLegalAction(game, "p1", Viewer.Seat("p1"), "forged_action", game.StateHash));
        AssertFails(RulesErrorCodes.IllegalActionId, RulesEngine.ApplyLegalAction(game, "p2", Viewer.Seat("p2"), "keep_hand", game.StateHash));

        game = AssertSuccess(RulesEngine.ApplyLegalAction(game, "p1", Viewer.Seat("p1"), "keep_hand", game.StateHash));
        AssertFails(RulesErrorCodes.IllegalActionId, RulesEngine.ApplyLegalAction(game, "p1", Viewer.Seat("p1"), "keep_hand", game.StateHash));
        AssertSuccess(RulesEngine.ApplyLegalAction(game, "p2", Viewer.Seat("p2"), "keep_hand", game.StateHash));
    }

    [Fact]
    [LibraryContract]
    public void ApplyLegalActionRejectsStaleStateHashes()
    {
        var game = TestGames.New("seed-stale-action");
        var staleHash = TestGames.CompleteSetup(game).StateHash;
        game = TestGames.PassPriorityRound(TestGames.CompleteSetup(game));

        Assert.Equal(["draw"], LegalActionIds(game, "p1"));
        game = AssertSuccess(ApplyLegal(game, "p1", "draw"));

        AssertFails(RulesErrorCodes.StaleGameState, RulesEngine.ApplyLegalAction(game, "p1", Viewer.Seat("p1"), "pass_priority", staleHash));
        AssertFails(RulesErrorCodes.IllegalActionId, ApplyLegal(game, "p1", "draw"));
        AssertSuccess(ApplyLegal(game, "p1", "pass_priority"));
    }

    [Fact]
    [Rule("704.5a")]
    [Rule("104.2a")]
    public void AStateBasedLossThatFinishesTheGameChangesTheStateHash()
    {
        var game = TestGames.CompleteSetup(TestGames.New("seed-finish-hash"));
        game = game.LosePlayer("p3", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null)).LosePlayer("p4", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));

        // The finishing step itself changes only the status, and that alone changes the hash.
        var lastLoss = game.LosePlayer("p2", "player_lost", RulesValue.EmptyMap, EventCause.StateBased(null));
        var finishedOnly = lastLoss.FinishIfDecided();
        Assert.Equal((GameStatus.Waiting, GameStatus.Finished), (lastLoss.Status, finishedOnly.Status));
        Assert.Equal(TestGames.Canonical(lastLoss with { Status = GameStatus.Finished }), TestGames.Canonical(finishedOnly));
        Assert.NotEqual(lastLoss.StateHash, finishedOnly.StateHash);

        // Through the untrusted path: the check before priority makes p2 lose and finishes the game.
        var before = WithPlayer(game, "p2", static player => player with { Life = 0 });
        var finished = AssertSuccess(ApplyLegal(before, "p1", "pass_priority"));
        Assert.Equal(GameStatus.Finished, finished.Status);
        Assert.NotEqual(before.StateHash, finished.StateHash);
        AssertFails(RulesErrorCodes.StaleGameState, RulesEngine.ApplyLegalAction(finished, "p1", Viewer.Seat("p1"), "pass_priority", before.StateHash));
    }

    [Fact]
    [LibraryContract]
    public void CallerArgumentsCannotOverrideTheLegalActionsIdentity()
    {
        var divination = new ObjectCharacteristics
        {
            IsCastable = true,
            CardTypes = ["Sorcery"],
            Effects = [new DrawCardsEffect(2, false, "controller", null)],
        };
        var seats = TestGames.SeatsWithLibraries([.. Enumerable.Repeat("divination", 10)], [], [], []);
        var game = AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New("seed-safe-cast", seats)));
        game = TestGames.WithZone(game, "p1", Zone.Hand, TestCards.Card("divination", "Divination", divination), TestCards.Card("divination", "Divination", divination));

        var casts = RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")).Where(static action => action.Type == "cast_spell").ToArray();
        var (first, second) = (casts[0], casts[1]);
        Assert.Equal(RulesValue.FromString("hand"), first.Args.Entries["source_zone"]);
        Assert.Equal(RulesValue.FromString("hand"), second.Args.Entries["source_zone"]);
        Assert.Empty(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p2")));

        AssertFails(RulesErrorCodes.EngineBoundActionArg, ApplyLegal(game, "p1", first.Id, ("object_id", second.Args.Entries["object_id"])));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", first.Id, ("target_id", "p2")));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", first.Id, ("costs", RulesValue.List([])), ("payment", "manual")));
        AssertSuccess(ApplyLegal(game, "p1", first.Id));
    }

    [Fact]
    [LibraryContract]
    public void TrustedCodeAppliesAnUnlistedActionDirectlyWhileTheBoundaryRejectsIt()
    {
        var game = AdvanceToPrecombatMain(TestGames.CompleteSetup(TestGames.New("seed-trusted-direct")));
        Assert.DoesNotContain(RulesEngine.LegalActions(game, "p1", Viewer.Seat("p1")), static action => action.Type == "begin_combat");

        var direct = AssertSuccess(RulesEngine.ApplyAction(game, TestGames.Action("begin_combat", "p1", "begin_combat")));

        Assert.Equal((TurnPhase.Combat, TurnStep.BeginningOfCombat), (direct.Turn.Phase, direct.Turn.Step));
        Assert.Equal(CombatPhase.DeclareAttackers, direct.Combat.Phase);
        AssertFails(RulesErrorCodes.IllegalActionId, ApplyLegal(game, "p1", "begin_combat"));
    }

    [Fact]
    [LibraryContract]
    public void TheBoundaryChecksTheViewerThenTheHashThenTheActionId()
    {
        var game = TestGames.New("seed-boundary-order");
        var kept = AssertSuccess(ApplyLegal(game, "p1", "keep_hand"));

        AssertFails(RulesErrorCodes.UnauthorizedViewer, RulesEngine.ApplyLegalAction(kept, "p2", Viewer.Seat("p1"), "forged", game.StateHash));
        AssertFails(RulesErrorCodes.UnauthorizedViewer, RulesEngine.ApplyLegalAction(kept, "p2", Viewer.Public, "keep_hand", kept.StateHash));
        AssertFails(RulesErrorCodes.UnauthorizedViewer, RulesEngine.ApplyLegalAction(kept, "p2", Viewer.Omniscient, "keep_hand", kept.StateHash));
        AssertFails(RulesErrorCodes.StaleGameState, RulesEngine.ApplyLegalAction(kept, "p2", Viewer.Seat("p2"), "forged", game.StateHash));
        AssertFails(RulesErrorCodes.IllegalActionId, RulesEngine.ApplyLegalAction(kept, "p2", Viewer.Seat("p2"), "forged", kept.StateHash));
        AssertFails(RulesErrorCodes.IllegalActionId, RulesEngine.ApplyLegalAction(kept, "p9", Viewer.Seat("p9"), "keep_hand", kept.StateHash));
    }

    [Fact]
    [LibraryContract]
    public void EngineBoundKeysAreReportedBeforeUndeclaredOrDuplicateKeys()
    {
        var game = TestGames.New("seed-boundary-args");
        game = KeepHands(TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan")), "p2", "p3", "p4");
        game = TestGames.ApplyAll(game, TestGames.Action("mulligan", "p1", "mulligan"));
        var handCard = game.Players["p1"].Zones.Hand[0].Id;

        AssertFails(RulesErrorCodes.EngineBoundActionArg, ApplyLegal(game, "p1", "bottom_hand", ("required_count", 0L)));
        AssertFails(RulesErrorCodes.EngineBoundActionArg, ApplyLegal(game, "p1", "bottom_hand", ("undeclared", 1L), ("required_count", 0L)));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", "bottom_hand", ("undeclared", 1L)));
        AssertFails(RulesErrorCodes.UnexpectedActionArgs, ApplyLegal(game, "p1", "bottom_hand", ("Object_Ids", TextList(handCard))));
        AssertFails(
            RulesErrorCodes.UnexpectedActionArgs,
            ApplyLegal(game, "p1", "bottom_hand", ("object_ids", TextList(handCard)), ("object_ids", TextList(handCard))));

        var bound = AssertSuccess(RulesEngine.BindLegalAction(
            game,
            "p1",
            Viewer.Seat("p1"),
            "bottom_hand",
            game.StateHash,
            [KeyValuePair.Create("object_ids", TextList(handCard))]));
        Assert.Equal(RulesValue.Map([("object_ids", TextList(handCard)), ("required_count", 1L)]), bound.Args);

        var applied = AssertSuccess(RulesEngine.ApplyAction(game, bound));
        var replayed = AssertSuccess(RulesEngine.Replay(
            RulesEngine.ReplayFromGame(
                game,
                [
                    TestGames.Action("mulligan", "p1", "mulligan"),
                    TestGames.Action("keep_hand", "p2", "keep_hand"),
                    TestGames.Action("keep_hand", "p3", "keep_hand"),
                    TestGames.Action("keep_hand", "p4", "keep_hand"),
                    TestGames.Action("mulligan", "p1", "mulligan"),
                    bound,
                ]),
            TestGames.Bundle));
        Assert.Equal(applied.StateHash, replayed.StateHash);
    }
}
