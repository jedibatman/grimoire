using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>
/// A seed's walk and the states its log replays to: <c>States[0]</c> is a newly created game and
/// <c>States[i + 1]</c> follows <c>Walk.Log[i]</c>.
/// </summary>
internal sealed record WalkTrace(int Seed, SeededWalker Walker, WalkResult Walk, ImmutableArray<GameState> States);

/// <summary>
/// The 32 property seeds, the fixture game each one starts from, and each seed's 400-step walk,
/// built once per seed and shared by the determinism properties.
/// </summary>
internal static class DeterminismWalks
{
    public const int SeedCount = 32;

    /// <summary>Every seed's trace, all started on the thread pool at first use so the property classes need not build them in turn.</summary>
    private static readonly Lazy<ImmutableArray<Task<WalkTrace>>> Traces =
        new(static () => [.. Enumerable.Range(1, SeedCount).Select(static seed => Task.Run(() => Build(seed)))]);

    /// <summary>A second walk of every seed, independent of the traces and also started on the thread pool at first use.</summary>
    private static readonly Lazy<ImmutableArray<Task<WalkResult>>> RepeatedWalks =
        new(static () => [.. Enumerable.Range(1, SeedCount).Select(static seed => Task.Run(() => new SeededWalker(WalkSeed(seed)).Walk(Start(seed))))]);

    /// <summary>The fixed property seeds 1 to 32.</summary>
    public static TheoryData<int> Seeds => new(Enumerable.Range(1, SeedCount));

    public static SnapshotBundle Bundle => TestCards.FixtureBundle;

    public static string GameSeed(int seed) => "determinism-game-" + seed.ToString(CultureInfo.InvariantCulture);

    public static string WalkSeed(int seed) => "determinism-walk-" + seed.ToString(CultureInfo.InvariantCulture);

    /// <summary>A freshly created game for the seed: the four fixture seats p1 to p4, each with its deck and commander.</summary>
    public static GameState Start(int seed) => TestGames.New(
        GameSeed(seed),
        TestCards.FixtureSeats,
        Bundle);

    /// <summary>A second walk of the seed's game with a new walker and a newly created game, not taken from its trace.</summary>
    public static WalkResult RepeatedWalk(int seed) => RepeatedWalks.Value[seed - 1].GetAwaiter().GetResult();

    /// <summary>The seed's walk and states, built once.</summary>
    public static WalkTrace Trace(int seed) => Traces.Value[seed - 1].GetAwaiter().GetResult();

    /// <summary>Asserts two games have equal canonical state, canonical events, and state hash.</summary>
    public static void AssertSameGame(GameState expected, GameState actual)
    {
        Assert.Equal(TestGames.Canonical(expected), TestGames.Canonical(actual));
        Assert.Equal(expected.Events.Select(TestGames.Canonical), actual.Events.Select(TestGames.Canonical));
        Assert.Equal(expected.StateHash, actual.StateHash);
    }

    /// <summary>A readable line for one logged step, for assertion messages.</summary>
    public static string Describe(int seed, WalkStep step) =>
        $"seed {seed.ToString(CultureInfo.InvariantCulture)} step {step.Index.ToString(CultureInfo.InvariantCulture)} {step.PlayerId} {step.ActionId}";

    /// <summary>
    /// Walks the seed and asserts the walk ran without a failure. It then replays the log alone from a
    /// newly created game through the untrusted boundary: each step passes its action identifier, its
    /// caller arguments, and the hash the previous step logged as the expected state hash, and must
    /// reach the hash it logged. The states that replay reaches are the trace's states.
    /// </summary>
    private static WalkTrace Build(int seed)
    {
        var walker = new SeededWalker(WalkSeed(seed));
        var walk = walker.Walk(Start(seed));
        Assert.True(walk.Failure is null, $"seed {seed.ToString(CultureInfo.InvariantCulture)} stopped after {walk.Log.Length.ToString(CultureInfo.InvariantCulture)} steps: {walk.Failure?.Code}");

        var game = Start(seed);
        var expectedHash = game.StateHash;
        var states = ImmutableArray.CreateBuilder<GameState>(walk.Log.Length + 1);
        states.Add(game);
        foreach (var step in walk.Log)
        {
            var applied = RulesEngine.ApplyLegalAction(game, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, expectedHash, step.Args);
            Assert.True(applied.IsSuccess, $"{Describe(seed, step)}: {applied.Error?.Code}");
            game = applied.Value;
            Assert.True(step.ExpectedStateHash == game.StateHash, $"{Describe(seed, step)}: the replayed hash differs from the logged hash");
            expectedHash = step.ExpectedStateHash;
            states.Add(game);
        }

        return new WalkTrace(seed, walker, walk, states.MoveToImmutable());
    }
}
