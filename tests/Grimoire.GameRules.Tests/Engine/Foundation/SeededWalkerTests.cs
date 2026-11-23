using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Engine.Foundation;

/// <summary>The walker's input filling, and fixture walks that apply every choice and replay to the same hashes.</summary>
public sealed class SeededWalkerTests
{
    private static readonly ImmutableArray<string> HandCards = ["p1:hand:0", "p1:hand:1", "p1:hand:2", "p1:hand:3"];
    private static readonly ImmutableArray<string> Attackers = ["p1:battlefield:0", "p1:battlefield:1"];
    private static readonly ImmutableArray<string> Defenders = ["p2", "p3", "p4"];
    private static readonly ImmutableArray<string> Blockers = ["p2:battlefield:0", "p2:battlefield:1", "p2:battlefield:2"];

    [Fact]
    public void WalkerFillsAnExactCountListWithTheLowestRankedDistinctOptions()
    {
        var walker = new SeededWalker("walk-seed");
        var input = new ActionInput
        {
            Key = "object_ids",
            Kind = "object_ids",
            Min = 2,
            Max = 2,
            Options = [.. HandCards.Select(static id => new ActionInputOption { Id = id, Value = id })],
        };
        var action = ListAction("bottom_hand", input);

        for (var step = 0L; step < 20; step++)
        {
            var filled = Assert.Single(walker.ChooseInputs(step, action));
            var expected = input.Options
                .OrderBy(option => SeededRank.Compute("walk-seed", "walk", step, "bottom_hand", "object_ids", option.Id), StringComparer.Ordinal)
                .Take(2)
                .Select(static option => option.Value);
            Assert.Equal("object_ids", filled.Key);
            Assert.Equal(RulesValue.List(expected), filled.Value);
        }
    }

    [Fact]
    public void WalkerDeclarationsNeverReuseAnAttackerABlockerOrABlockedAttacker()
    {
        var walker = new SeededWalker("walk-seed");
        var declareAttackers = ListAction("declare_attackers", new ActionInput
        {
            Key = "attackers",
            Kind = "attackers",
            Required = false,
            Min = 0,
            Max = 2,
            Options =
            [
                .. from attacker in Attackers
                   from defender in Defenders
                   select Row(attacker + ":attacks:" + defender, ("attacker_id", attacker), ("defending_player_id", defender)),
            ],
        });
        var declareBlockers = ListAction("declare_blockers", new ActionInput
        {
            Key = "blockers",
            Kind = "blockers",
            Required = false,
            Min = 0,
            Max = 3,
            Options =
            [
                .. from blocker in Blockers
                   from attacker in Attackers
                   select Row(blocker + ":blocks:" + attacker, ("blocker_id", blocker), ("attacker_id", attacker)),
            ],
        });

        var attackCounts = new SortedSet<int>();
        var blockCounts = new SortedSet<int>();
        for (var step = 0L; step < 64; step++)
        {
            var attacks = Rows(Assert.Single(walker.ChooseInputs(step, declareAttackers)).Value);
            Assert.Equal(attacks.Length, attacks.Select(static row => row["attacker_id"]).Distinct().Count());
            attackCounts.Add(attacks.Length);

            var blocks = Rows(Assert.Single(walker.ChooseInputs(step, declareBlockers)).Value);
            Assert.Equal(blocks.Length, blocks.Select(static row => row["blocker_id"]).Distinct().Count());
            Assert.Equal(blocks.Length, blocks.Select(static row => row["attacker_id"]).Distinct().Count());
            blockCounts.Add(blocks.Length);
        }

        // Subsets vary in size and never exceed the two attackers.
        Assert.True(attackCounts.Count > 1 && attackCounts.Max <= 2);
        Assert.True(blockCounts.Count > 1 && blockCounts.Max <= 2);
    }

    [Fact]
    public void WalkerRefusesAnInputKindItCannotFill()
    {
        var action = ListAction("dance", new ActionInput { Key = "steps", Kind = "dance_steps", Options = [new ActionInputOption { Id = "waltz", Value = "waltz" }] });

        Assert.Throws<InvalidOperationException>(() => new SeededWalker("walk-seed").ChooseInputs(0, action));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(24)]
    [InlineData(27)]
    public void FixtureWalksApplyEveryChoiceAndReplayToTheSameHashes(int seed)
    {
        var suffix = seed.ToString(CultureInfo.InvariantCulture);
        var start = FixtureGame("seed-" + suffix);

        var walk = new SeededWalker("walk-" + suffix).Walk(start);

        Assert.Null(walk.Failure);
        Assert.Equal(SeededWalker.PropertyStepLimit, walk.Log.Length);
        Assert.Contains(walk.Log, static step => step.ActionId == "bottom_hand" || step.ActionId.StartsWith("declare_", StringComparison.Ordinal));

        var replayed = FixtureGame("seed-" + suffix);
        foreach (var step in walk.Log)
        {
            var result = RulesEngine.ApplyLegalAction(replayed, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, replayed.StateHash, step.Args);
            Assert.True(result.IsSuccess, $"step {step.Index} {step.ActionId}: {result.Error?.Code}");
            replayed = result.Value;
            Assert.Equal(step.ExpectedStateHash, replayed.StateHash);
        }

        Assert.Equal(walk.Final.Events.Select(static e => e.Hash), replayed.Events.Select(static e => e.Hash));
    }

    private static GameState FixtureGame(string seed) => TestGames.New(
        seed,
        [.. TestCards.FixtureDecks.Select(static (deck, index) => new Seat { PlayerId = "p" + (index + 1).ToString(CultureInfo.InvariantCulture), Library = deck })],
        TestCards.Bundle(TestCards.FixtureCapabilities));

    private static GameAction ListAction(string id, ActionInput input) =>
        TestGames.Action(id, "p1", id) with { InputKeys = [input.Key], Inputs = [input] };

    private static ActionInputOption Row(string id, params (string Key, RulesValue Value)[] entries) =>
        new() { Id = id, Value = RulesValue.Map(entries) };

    private static ImmutableArray<ImmutableSortedDictionary<string, RulesValue>> Rows(RulesValue value) =>
        [.. Assert.IsType<RulesList>(value).Items.Select(static item => Assert.IsType<RulesMap>(item).Entries)];
}
