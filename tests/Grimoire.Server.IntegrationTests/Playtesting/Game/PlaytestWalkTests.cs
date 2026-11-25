using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>
/// The 24 seeded walks over the curated fixture decks, one class per human deck so the four
/// groups run in parallel. Each walk runs twice, in separate service providers, and must make
/// the same decisions, log the same reasons, and pass the same hashes; its action count and
/// final hash must match the pins in <c>walks.json</c>; then replay must reach every retained
/// hash and the final one.
/// </summary>
public abstract class PlaytestWalkTests
{
    /// <summary>The walks whose human seat holds <paramref name="humanDeck"/>.</summary>
    protected static TheoryData<string> WalksFor(int humanDeck) =>
        [.. PlaytestGameFixtures.Walks.Where(walk => walk.HumanDeck == humanDeck).Select(static walk => walk.Name)];

    protected static void Walk(string name)
    {
        var walk = PlaytestGameFixtures.Walks.Single(walk => walk.Name == name);
        var first = Run(walk);
        var second = Run(walk);

        Assert.Equal(first.Trace, second.Trace);
        Assert.Equal(first.Final.StateHash, second.Final.StateHash);

        // Pinned in the fixture, so a change in any process, runtime, or engine shows here.
        Assert.Equal(walk.Actions, first.Final.ActionLog.Count);
        Assert.Equal(walk.FinalStateHash, first.Final.StateHash);
        Assert.All(first.Advances, static advance => Assert.Null(advance.Failure));
        Assert.True(first.Final.ActionLog.Count >= PlaytestWalker.ActionLimit);

        Assert.Superset(Required, Reasons(first));

        // The log chains: each entry starts where the one before it ended.
        for (var index = 1; index < first.Final.ActionLog.Count; index++)
        {
            Assert.Equal(first.Final.ActionLog[index - 1].StateHashAfter, first.Final.ActionLog[index].StateHashBefore);
        }

        using var services = PlaytestGameFixtures.NewServices();
        var replayed = services.GetRequiredService<IPlaytestSession>().Replay(first.Final);
        Assert.True(replayed.IsSuccess, replayed.Error?.Code);
        Assert.Equal(first.Final.StateHash, replayed.Value.StateHash);
    }

    /// <summary>Reasons every walk reaches: setup, a draw, a land, mana, and passing.</summary>
    private static readonly ImmutableHashSet<string> Required = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        "keep_opening_hand",
        "draw_required_card",
        "play_available_land",
        "develop_mana",
        "pass_no_useful_action");

    /// <summary>The reasons of the AI decisions in a walk's log.</summary>
    internal static ImmutableHashSet<string> Reasons(PlaytestWalkResult walk) =>
        walk.Final.ActionLog
            .Select(static entry => entry.Public.Entries.TryGetValue("reason", out var reason) ? ((RulesText)reason).Value : null)
            .OfType<string>()
            .ToImmutableHashSet(StringComparer.Ordinal);

    internal static PlaytestWalkResult Run(FixtureWalk walk)
    {
        using var services = PlaytestGameFixtures.NewServices();
        var session = services.GetRequiredService<IPlaytestSession>();
        return new PlaytestWalker(session).Walk(PlaytestDriver.Start(session, PlaytestGameFixtures.Table(walk.Seed, walk.HumanDeck)));
    }
}

public sealed class PlaytestWalkSimicTests : PlaytestWalkTests
{
    public static TheoryData<string> Walks => WalksFor(0);

    [Theory]
    [MemberData(nameof(Walks))]
    public void WalksDeterministicallyAndReplays(string walk) => Walk(walk);
}

public sealed class PlaytestWalkGruulTests : PlaytestWalkTests
{
    public static TheoryData<string> Walks => WalksFor(1);

    [Theory]
    [MemberData(nameof(Walks))]
    public void WalksDeterministicallyAndReplays(string walk) => Walk(walk);
}

public sealed class PlaytestWalkAzoriusTests : PlaytestWalkTests
{
    public static TheoryData<string> Walks => WalksFor(2);

    [Theory]
    [MemberData(nameof(Walks))]
    public void WalksDeterministicallyAndReplays(string walk) => Walk(walk);
}

public sealed class PlaytestWalkRakdosTests : PlaytestWalkTests
{
    public static TheoryData<string> Walks => WalksFor(3);

    [Theory]
    [MemberData(nameof(Walks))]
    public void WalksDeterministicallyAndReplays(string walk) => Walk(walk);
}

/// <summary>The curated walk fixtures themselves.</summary>
public sealed class PlaytestWalkFixtureTests
{
    [Fact]
    public void TheWalksTogetherReachAiAttacksBlocksAndACommanderReturn()
    {
        var reasons = PlaytestGameFixtures.Walks
            .AsParallel()
            .SelectMany(static walk => PlaytestWalkTests.Reasons(PlaytestWalkTests.Run(walk)))
            .ToImmutableHashSet(StringComparer.Ordinal);

        Assert.Superset(
            ImmutableHashSet.Create(StringComparer.Ordinal, "declare_attacks", "declare_blocks", "assign_combat_damage", "return_commander_to_command_zone"),
            reasons);
        Assert.DoesNotContain("unknown_action_type", reasons);
    }

    [Fact]
    public void EveryFixtureCardIsSupported()
    {
        var capabilities = PlaytestGameFixtures.Bundle.Capabilities!;

        Assert.Empty(capabilities.UnsupportedCardIds);
        Assert.Equal(
            PlaytestGameFixtures.Cards.Select(static card => card.Id).Order(StringComparer.Ordinal),
            PlaytestGameFixtures.Bundle.Catalog!.CardsByOracleId.Keys);
    }

    [Fact]
    public void FourDecksOfFortyCardsWithFixtureCommanders()
    {
        var decks = PlaytestGameFixtures.Decks;

        Assert.Equal(4, decks.Length);
        Assert.Equal(4, decks.Select(static deck => deck.Id).Distinct().Count());
        Assert.All(decks, static deck =>
        {
            Assert.Equal(40, deck.Cards.Sum(static entry => entry.Count));
            Assert.Contains(PlaytestGameFixtures.Cards, card => card.Id == deck.Commander);
            Assert.All(deck.Cards, static entry => Assert.Contains(PlaytestGameFixtures.Cards, card => card.Id == entry.Card));
        });
    }

    [Fact]
    public void TwentyFourWalksSixPerHumanDeck()
    {
        var walks = PlaytestGameFixtures.Walks;

        Assert.Equal(24, walks.Length);
        Assert.Equal(24, walks.Select(static walk => walk.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(Enumerable.Range(0, 4), deck => Assert.Equal(6, walks.Count(walk => walk.HumanDeck == deck)));
        Assert.All(walks, static walk => Assert.False(string.IsNullOrEmpty(walk.Seed)));
    }
}
