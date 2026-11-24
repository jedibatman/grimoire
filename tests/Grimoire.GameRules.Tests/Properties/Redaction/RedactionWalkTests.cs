using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>
/// The redaction properties over 32 seeded fixture walks, checked at the start, every 25th step,
/// and the final step of each walk. The walk is replayed through the untrusted boundary from its log
/// so each checkpoint is a state the walk reached.
/// </summary>
public sealed class RedactionWalkTests
{
    private const int SeedCount = 32;
    private const int CheckpointInterval = 25;

    private static readonly ConcurrentDictionary<int, Lazy<ImmutableSortedSet<string>>> Allowances = new();

    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, SeedCount)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public void RedactionHoldsAtEveryWalkCheckpoint(int seed) => Assert.NotNull(AllowancesShown(seed));

    /// <summary>
    /// Each allowance removes a payload at some walk checkpoint, so the checks on removed payloads
    /// (a real card of the seat's own library, the top card for a scry, no other hidden object, and
    /// the same cards as a set after a library permutation) run on walk states, not only in scripted
    /// scenarios.
    /// </summary>
    [Fact]
    public void EveryRevealAllowanceRemovesAPayloadAtSomeWalkCheckpoint()
    {
        var shown = Enumerable.Range(1, SeedCount).SelectMany(AllowancesShown).ToHashSet(StringComparer.Ordinal);

        Assert.Superset(RevealAllowlist.Entries.Select(static entry => entry.Name).ToHashSet(StringComparer.Ordinal), shown);
    }

    private static ImmutableSortedSet<string> AllowancesShown(int seed) =>
        Allowances.GetOrAdd(seed, static key => new Lazy<ImmutableSortedSet<string>>(() => Walk(key))).Value;

    /// <summary>Walks the seed, asserts the properties at every checkpoint, and returns the allowances that removed a payload.</summary>
    private static ImmutableSortedSet<string> Walk(int seed)
    {
        var suffix = seed.ToString(CultureInfo.InvariantCulture);
        var start = FixtureGame("seed-" + suffix);
        var walk = new SeededWalker("walk-" + suffix).Walk(start);
        Assert.NotEmpty(walk.Log);

        var game = start;
        var shown = RedactionProperties.AssertHold(game, $"walk {suffix}, start");
        for (var index = 0; index < walk.Log.Length; index++)
        {
            var step = walk.Log[index];
            var result = RulesEngine.ApplyLegalAction(game, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, game.StateHash, step.Args);
            Assert.True(result.IsSuccess, $"walk {suffix}, step {index + 1} {step.ActionId}: {result.Error?.Code}");
            game = result.Value;
            Assert.Equal(step.ExpectedStateHash, game.StateHash);

            var count = index + 1;
            if (count % CheckpointInterval == 0 || count == walk.Log.Length)
            {
                shown = shown.Union(RedactionProperties.AssertHold(game, $"walk {suffix}, step {count} ({step.ActionId})"));
            }
        }

        return shown;
    }

    private static GameState FixtureGame(string seed) => TestGames.New(
        seed,
        TestCards.FixtureSeats,
        TestCards.FixtureBundle);
}
