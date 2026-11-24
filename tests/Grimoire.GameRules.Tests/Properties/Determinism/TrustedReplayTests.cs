using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// The same seed and actions give equal canonical state, events, and hash through the replay facade:
/// each walk's steps, bound with <c>BindLegalAction</c> and replayed with <c>Replay</c> from the
/// game's creation inputs, reproduce the walked game (design Decisions 7 and 12).
/// </summary>
public sealed class TrustedReplayTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheWalkBoundAsATrustedReplayReproducesTheGame(int seed)
    {
        var trace = DeterminismWalks.Trace(seed);
        var bound = trace.Walk.Log.Select((step, index) =>
        {
            var state = trace.States[index];
            var action = RulesEngine.BindLegalAction(state, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, state.StateHash, step.Args);
            Assert.True(action.IsSuccess, $"{DeterminismWalks.Describe(seed, step)}: {action.Error?.Code}");
            return action.Value;
        }).ToImmutableArray();

        var replayed = RulesEngine.Replay(RulesEngine.ReplayFromGame(trace.States[0], bound), DeterminismWalks.Bundle);

        Assert.True(replayed.IsSuccess, $"action {replayed.Error?.ActionIndex?.ToString(CultureInfo.InvariantCulture)}: {replayed.Error?.Code}");
        DeterminismWalks.AssertSameGame(trace.Walk.Final, replayed.Value);
    }
}
