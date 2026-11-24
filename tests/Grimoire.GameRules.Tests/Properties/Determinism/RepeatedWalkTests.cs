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
}
