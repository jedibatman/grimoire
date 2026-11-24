using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// At every state of each seed's walk, the memoized state hash equals a fresh computation on a copy
/// and a direct hash of the canonical state (design Decisions 4 and 12).
/// </summary>
public sealed class StateHashMemoTests
{
    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void TheMemoizedStateHashEqualsAFreshComputationOnACopy(int seed)
    {
        var states = DeterminismWalks.Trace(seed).States;
        var hashes = new (string Memoized, string Copy, string Direct)[states.Length];

        // A state hash costs one canonical pass over the state, so the states are hashed in parallel.
        Parallel.For(0, states.Length, index =>
        {
            var state = states[index];
            var memoized = state.StateHash;
            var copy = state with { };
            hashes[index] = (memoized, copy.StateHash, CanonicalHash.OfRecord(CanonicalHash.StateTag, state));
        });

        for (var index = 0; index < states.Length; index++)
        {
            Assert.Equal(hashes[index].Memoized, hashes[index].Copy);
            Assert.Equal(hashes[index].Memoized, hashes[index].Direct);
            Assert.Equal(hashes[index].Memoized, states[index].StateHash);
        }
    }
}
