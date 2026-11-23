using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Canonical;

/// <summary>Pinned <c>sha256-rank-v1</c> ranks and shuffle order, and a pinned three-event chain.</summary>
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

    [Fact]
    public void ChainsThreeEventsOverRawDigests()
    {
        var state = new GameState()
            .AppendEvent("card_drawn", "p1", "o1", Zone.Hand, RulesValue.EmptyMap)
            .AppendEvent("land_played", "p1", "o1", Zone.Battlefield, RulesValue.EmptyMap)
            .AppendEvent("priority_passed", "p2", null, null, RulesValue.EmptyMap);

        Assert.Equal([0L, 1L, 2L], state.Events.Select(static gameEvent => gameEvent.Index));
        Assert.Equal(
            [
                "42b4f93ae0734d2a967f9f91e775a3075df1ddffa2449f248e5f99a5e69a5bca",
                "a42553a4b16906387e1f9a5083e363a0ebd9c2a3e5fa16dcfc3fff97fd96023a",
                "629bb239e1e7ecfb1c7a2ceb621115cda78e902c737daf29a240d2631ada43b6",
            ],
            state.Events.Select(static gameEvent => gameEvent.Hash));
        Assert.Equal("975c5166f90f45209425d818f30b0492ac829bd133f6f8f9be6382961db86a4e", state.EventChain);
    }

    [Fact]
    public void StartsTheChainAtSixtyFourZeros() => Assert.Equal(new string('0', 64), new GameState().EventChain);
}
