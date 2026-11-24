using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// Each seed's walk runs its full 400 steps through the untrusted boundary, and replaying its log
/// alone (action identifier, caller arguments, and expected hash) from a newly created game through
/// <c>ApplyLegalAction</c> reproduces every logged hash and the live game's events (design Decision 12).
/// </summary>
public sealed class WalkLogReplayTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void WalksRunTheirFullLengthThroughTheBoundary(int seed)
    {
        var walk = DeterminismWalks.Trace(seed).Walk;

        Assert.Null(walk.Failure);
        Assert.Equal(SeededWalker.PropertyStepLimit, walk.Log.Length);
        Assert.Equal(Enumerable.Range(0, walk.Log.Length).Select(static index => (long)index), walk.Log.Select(static step => step.Index));
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public void ReplayingTheWalkLogThroughTheBoundaryReproducesEveryHashAndEvent(int seed)
    {
        // The trace is the log replay: building it asserts every logged hash, step by step.
        var trace = DeterminismWalks.Trace(seed);
        var replayed = trace.States[^1];

        Assert.Equal(trace.Walk.Log.Select(static step => step.ExpectedStateHash), trace.States.Skip(1).Select(static state => state.StateHash));
        Assert.Equal(trace.Walk.Final.Events.Select(static gameEvent => gameEvent.Hash), replayed.Events.Select(static gameEvent => gameEvent.Hash));
        Assert.Equal(trace.Walk.Final.EventChain, replayed.EventChain);
        DeterminismWalks.AssertSameGame(trace.Walk.Final, replayed);
    }
}
