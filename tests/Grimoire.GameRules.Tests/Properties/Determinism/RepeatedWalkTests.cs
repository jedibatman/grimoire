using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// The same seed and actions give equal canonical state, events, and hash: a second, independent walk
/// of each seed chooses the same actions and arguments and reaches the same game (design Decision 12).
/// </summary>
public sealed class RepeatedWalkTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheSameSeedAndActionsGiveEqualCanonicalStateEventsAndHash(int seed)
    {
        var first = DeterminismWalks.Trace(seed).Walk;

        var second = DeterminismWalks.RepeatedWalk(seed);

        Assert.Null(second.Failure);
        Assert.Equal(first.Log.Length, second.Log.Length);
        for (var index = 0; index < first.Log.Length; index++)
        {
            var expected = first.Log[index];
            var actual = second.Log[index];
            Assert.Equal(expected.PlayerId, actual.PlayerId);
            Assert.Equal(expected.ActionId, actual.ActionId);
            Assert.Equal(expected.Args, actual.Args);
            Assert.Equal(expected.ExpectedStateHash, actual.ExpectedStateHash);
        }

        DeterminismWalks.AssertSameGame(first.Final, second.Final);
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheSameSeedAndActionsGiveTheSameLegalActionOrderAtEveryState(int seed)
    {
        var trace = DeterminismWalks.Trace(seed);
        var game = DeterminismWalks.Start(seed);

        for (var index = 0; index < trace.States.Length; index++)
        {
            var expected = trace.States[index];
            foreach (var playerId in expected.TurnOrder)
            {
                var viewer = Viewer.Seat(playerId);
                Assert.Equal(
                    RulesEngine.LegalActions(expected, playerId, viewer).Select(TestGames.Canonical),
                    RulesEngine.LegalActions(game, playerId, viewer).Select(TestGames.Canonical));
            }

            if (index < trace.Walk.Log.Length)
            {
                var step = trace.Walk.Log[index];
                var applied = RulesEngine.ApplyLegalAction(game, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, game.StateHash, step.Args);
                Assert.True(applied.IsSuccess, DeterminismWalks.Describe(seed, step));
                game = applied.Value;
            }
        }
    }
}
