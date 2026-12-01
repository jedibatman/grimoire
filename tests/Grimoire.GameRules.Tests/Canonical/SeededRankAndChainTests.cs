using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Canonical;

/// <summary>Pinned <c>sha256-rank-v1</c> ranks and shuffle order, and a pinned three-digest event chain.</summary>
public sealed class SeededRankAndChainTests
{
    [Fact]
    public void ComputesThePinnedRank() =>
        Assert.Equal(
            "52b907873fbbe64fa3409f64c8517ab4504ffd6c7749c2f2bdfeb2ba7c7822a0",
            SeededRank.Compute("seed-1", "walk", 3L));

    [Fact]
    public void RefusesAnEmptySeed() => Assert.Throws<ArgumentException>(() => SeededRank.Compute(string.Empty, "walk"));

    [Fact]
    public void ShufflesByRankForTheSeedScopeAndPlayer()
    {
        var shuffled = SeededRank.Shuffle(["a", "b", "c", "d", "e"], static id => id, "42", SeededRank.SetupScope, "p1");

        Assert.Equal(["d", "c", "a", "e", "b"], shuffled);
        Assert.NotEqual(shuffled, SeededRank.Shuffle(["a", "b", "c", "d", "e"], static id => id, "42", SeededRank.SetupScope, "p2"));
    }

    [Fact]
    public void NamesTheMulliganAndSearchScopes()
    {
        Assert.Equal("setup", SeededRank.SetupScope);
        Assert.Equal("mulligan:2", SeededRank.MulliganScope(2));
        Assert.Equal("search:s7", SeededRank.SearchScope("s7"));
    }

    /// <summary>
    /// Pins <c>CanonicalHash.ExtendChain</c> over three fixed raw digests. No event record is
    /// involved, so the vector depends only on the chain rule, never on what an event carries.
    /// </summary>
    [Fact]
    public void ChainsThreeEventsOverRawDigests()
    {
        string[] digests =
        [
            "42b4f93ae0734d2a967f9f91e775a3075df1ddffa2449f248e5f99a5e69a5bca",
            "a42553a4b16906387e1f9a5083e363a0ebd9c2a3e5fa16dcfc3fff97fd96023a",
            "629bb239e1e7ecfb1c7a2ceb621115cda78e902c737daf29a240d2631ada43b6",
        ];

        var chains = new List<string>();
        var chain = CanonicalHash.InitialChain;
        foreach (var digest in digests)
        {
            chain = CanonicalHash.ExtendChain(chain, digest);
            chains.Add(chain);
        }

        Assert.Equal(
            [
                "13626bb9e82bc1c3b6198f21cf1cbe94c988ef15e63b1a0d548ccd2d8a2df482",
                "27f76e080772c4d7a40bdcf8743affb8acc93422fc69a03a00b1c307d7cc0986",
                "975c5166f90f45209425d818f30b0492ac829bd133f6f8f9be6382961db86a4e",
            ],
            chains);
    }

    [Fact]
    public void StartsTheChainAtSixtyFourZeros() => Assert.Equal(new string('0', 64), new GameState().EventChain);
}
