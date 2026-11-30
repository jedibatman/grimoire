using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>Replay from creation inputs, dispatcher failures, the state hash memo across copies, and the walker skeleton.</summary>
public sealed class ReplayAndMemoTests
{
    [Fact]
    [LibraryContract]
    public void ReplayWithoutActionsReproducesTheCreatedGame()
    {
        var game = TestGames.New("seed-replay");
        var replay = RulesEngine.ReplayFromGame(game, []);

        var replayed = RulesEngine.Replay(replay, TestGames.Bundle);

        Assert.True(replayed.IsSuccess);
        Assert.Equal(game.StateHash, replayed.Value.StateHash);
        Assert.Equal(game.Events, replayed.Value.Events);
    }

    [Fact]
    [LibraryContract]
    public void ReplayRejectsADifferentSnapshotBeforeCreatingTheGame()
    {
        var replay = RulesEngine.ReplayFromGame(TestGames.New("seed-replay"), []);
        var otherBundle = TestCards.Bundle(TestCards.BasicLandCapability("forest", "Forest", "G"));

        var replayed = RulesEngine.Replay(replay, otherBundle);

        Assert.Equal(RulesErrorCodes.SnapshotDigestMismatch, replayed.Error?.Code);
        Assert.Null(replayed.Error?.ActionIndex);
    }

    [Fact]
    [LibraryContract]
    public void ReplayReportsTheIndexOfTheFirstFailingAction()
    {
        var game = TestGames.New("seed-replay");
        var replay = RulesEngine.ReplayFromGame(game, [TestGames.Action("dance", "p1", "dance")]);

        var replayed = RulesEngine.Replay(replay, TestGames.Bundle);

        Assert.Equal(RulesErrorCodes.UnsupportedAction, replayed.Error?.Code);
        Assert.Equal(0, replayed.Error?.ActionIndex);
        Assert.Equal(RulesErrorCodes.UnsupportedAction, RulesEngine.ApplyAction(game, TestGames.Action("dance", "p1", "dance")).Error?.Code);
    }

    [Fact]
    [LibraryContract]
    public void ReplayStopsAtTheFirstFailingActionAndAppliesNoLaterAction()
    {
        var game = TestGames.New("seed-replay");
        var replay = RulesEngine.ReplayFromGame(
            game,
            [TestGames.Action("keep_hand", "p1", "keep_hand"), TestGames.Action("dance", "p2", "dance"), null!]);

        var replayed = RulesEngine.Replay(replay, TestGames.Bundle);

        // The later null action would fail as invalid_trusted_input at index 2 if replay went on.
        Assert.Equal(RulesErrorCodes.UnsupportedAction, replayed.Error?.Code);
        Assert.Equal(1, replayed.Error?.ActionIndex);
    }

    [Fact]
    [LibraryContract]
    public void ReplayRejectsANullActionWithItsIndex()
    {
        var replay = RulesEngine.ReplayFromGame(TestGames.New("seed-replay"), [null!]);

        var replayed = RulesEngine.Replay(replay, TestGames.Bundle);

        Assert.Equal(RulesErrorCodes.InvalidTrustedInput, replayed.Error?.Code);
        Assert.Equal(0, replayed.Error?.ActionIndex);
    }

    [Fact]
    [LibraryContract]
    public void ReplayWhoseGameCannotBeCreatedHasNoActionIndex()
    {
        var replay = RulesEngine.ReplayFromGame(TestGames.New("seed-replay"), [TestGames.Action("dance", "p1", "dance")]) with { Seed = "" };

        var replayed = RulesEngine.Replay(replay, TestGames.Bundle);

        Assert.Equal(RulesErrorCodes.InvalidSeed, replayed.Error?.Code);
        Assert.Null(replayed.Error?.ActionIndex);
    }

    [Fact]
    [LibraryContract]
    public void StateHashReadBeforeACopyIsNotCarriedIntoAChangedCopy()
    {
        var game = TestGames.New("seed-memo");
        var hash = game.StateHash;

        var unchanged = game with { };
        var changed = game with { Seed = "seed-changed" };

        Assert.Equal(hash, unchanged.StateHash);
        Assert.NotEqual(hash, changed.StateHash);
        Assert.Equal(TestGames.New("seed-memo").StateHash, hash);
        Assert.Equal(hash, game.StateHash);
        Assert.Equal(changed.StateHash, (TestGames.New("seed-memo") with { Seed = "seed-changed" }).StateHash);
    }

    [Fact]
    [LibraryContract]
    public void StateHashReadAfterACopyMatchesAFreshComputation()
    {
        var game = TestGames.New("seed-memo");

        var changed = game with { Seed = "seed-changed" };
        var changedHash = changed.StateHash;
        var hash = game.StateHash;

        Assert.NotEqual(hash, changedHash);
        Assert.Equal(TestGames.New("seed-memo").StateHash, hash);
        Assert.Equal((TestGames.New("seed-memo") with { Seed = "seed-changed" }).StateHash, changedHash);
        Assert.Equal(hash, (game with { }).StateHash);
    }

    [Fact]
    [LibraryContract]
    public void WalkerStopsWithAnEmptyLogWhenNoSeatCanAct()
    {
        var finished = TestGames.New("seed-walk") with { Status = GameStatus.Finished };

        var walk = new SeededWalker("walk-seed").Walk(finished);

        Assert.Empty(walk.Log);
        Assert.Null(walk.Failure);
        Assert.Same(finished, walk.Final);
        Assert.Null(SeededWalker.ActingSeat(finished));
    }

    [Fact]
    [LibraryContract]
    public void WalkerChoicesDependOnlyOnTheSeedStepAndActionIdentifier()
    {
        GameAction[] actions = [TestGames.Action("a", "p1", "pass_priority"), TestGames.Action("b", "p1", "pass_priority"), TestGames.Action("c", "p1", "pass_priority")];
        var walker = new SeededWalker("walk-seed");

        var chosen = Enumerable.Range(0, 20).Select(step => walker.ChooseAction(step, [.. actions]).Id).ToArray();

        Assert.Equal(chosen, Enumerable.Range(0, 20).Select(step => walker.ChooseAction(step, [.. actions.Reverse()]).Id));
        Assert.Equal(chosen, Enumerable.Range(0, 20).Select(step => new SeededWalker("walk-seed").ChooseAction(step, [.. actions]).Id));
        Assert.True(chosen.Distinct(StringComparer.Ordinal).Count() > 1);
    }
}
