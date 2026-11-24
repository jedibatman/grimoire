using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Performance;

/// <summary>A performance walk: its game and walk seeds, the created game it starts from, and the walk.</summary>
internal sealed record PerformanceWalk(int SeedIndex, string GameSeed, string WalkSeed, GameState Start, WalkResult Walk);

/// <summary>
/// Games and walks for the performance budgets. Every game has four 100-card Commander seats: each
/// fixture deck cycled to 99 library cards, plus the seat's fixture commander. Performance walks
/// are seeded-walker games capped at <see cref="StepLimit"/> steps, separate from the 400-step
/// property walks. Seeds are drawn in a fixed sequence, and the first <see cref="WalkCount"/>
/// walks that reach both <see cref="MinimumActions"/> actions and <see cref="MinimumEvents"/>
/// events are kept; drawing stops after <see cref="SeedLimit"/> seeds.
/// </summary>
internal static class PerformanceWalks
{
    public const int StepLimit = 2_500;
    public const int MinimumActions = 1_000;
    public const int MinimumEvents = 2_000;
    public const int SeedLimit = 50;
    public const int WalkCount = 3;
    public const int WarmupIterations = 10;
    public const int LibrarySize = 99;

    private static readonly Lazy<(ImmutableArray<PerformanceWalk> Kept, int SeedsDrawn)> Drawn = new(Draw);

    /// <summary>The fixture capabilities, commanders included.</summary>
    public static SnapshotBundle Bundle { get; } = TestCards.FixtureBundle;

    /// <summary>Four 100-card seats: each fixture deck cycled to 99 library cards and the seat's fixture commander.</summary>
    public static ImmutableArray<Seat> Seats { get; } =
    [
        .. TestCards.FixtureSeats.Select(static seat => seat with
        {
            Library = [.. Enumerable.Range(0, LibrarySize).Select(position => seat.Library[position % seat.Library.Length])],
        }),
    ];

    /// <summary>The kept walks, in seed order.</summary>
    public static ImmutableArray<PerformanceWalk> Kept => Drawn.Value.Kept;

    /// <summary>How many seeds were drawn to find the kept walks.</summary>
    public static int SeedsDrawn => Drawn.Value.SeedsDrawn;

    /// <summary>Creates a performance game and asserts that creation succeeds.</summary>
    public static GameState NewGame(string seed)
    {
        var result = RulesEngine.NewGame(Bundle, Format.Commander, Seats, seed);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    /// <summary>Whether a walk is long enough to be kept.</summary>
    public static bool Qualifies(WalkResult walk) =>
        walk.Log.Length >= MinimumActions && walk.Final.Events.Count >= MinimumEvents;

    private static (ImmutableArray<PerformanceWalk>, int) Draw()
    {
        var kept = ImmutableArray.CreateBuilder<PerformanceWalk>();
        var index = 0;
        while (index < SeedLimit && kept.Count < WalkCount)
        {
            index++;
            var number = index.ToString(CultureInfo.InvariantCulture);
            var gameSeed = "perf-game-" + number;
            var walkSeed = "perf-walk-" + number;
            var start = NewGame(gameSeed);
            var walk = new SeededWalker(walkSeed).Walk(start, StepLimit);
            Assert.True(walk.Failure is null, $"walk {number} failed at step {walk.Log.Length}: {walk.Failure?.Code}");
            if (Qualifies(walk))
            {
                kept.Add(new PerformanceWalk(index, gameSeed, walkSeed, start, walk));
            }
        }

        Assert.True(kept.Count > 0, $"No walk among {SeedLimit} seeds reached {MinimumActions} actions and {MinimumEvents} events.");
        return (kept.ToImmutable(), index);
    }

    /// <summary>The machine, OS, and runtime the measurements ran on.</summary>
    public static string Environment() =>
        $"{RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, " +
        $"{System.Environment.ProcessorCount} logical processors, {RuntimeInformation.FrameworkDescription}, " +
        $"server GC {System.Runtime.GCSettings.IsServerGC}, debugger {Debugger.IsAttached}";

    /// <summary>The working set in mebibytes.</summary>
    public static string WorkingSet() =>
        (System.Environment.WorkingSet / (1024.0 * 1024.0)).ToString("F0", CultureInfo.InvariantCulture) + " MiB";

    /// <summary>Elapsed milliseconds since a <see cref="Stopwatch.GetTimestamp"/> value.</summary>
    public static double MillisecondsSince(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    /// <summary>The nearest-rank percentile of samples.</summary>
    public static double Percentile(IReadOnlyCollection<double> samples, double percent)
    {
        var ordered = samples.Order().ToArray();
        var rank = (int)Math.Ceiling(percent / 100.0 * ordered.Length);
        return ordered[Math.Clamp(rank - 1, 0, ordered.Length - 1)];
    }

    /// <summary>Count, min, p50, p95, p99, and max of samples in milliseconds.</summary>
    public static string Summary(IReadOnlyCollection<double> samples) => string.Create(
        CultureInfo.InvariantCulture,
        $"n={samples.Count} min={samples.Min():F3} p50={Percentile(samples, 50):F3} p95={Percentile(samples, 95):F3} p99={Percentile(samples, 99):F3} max={samples.Max():F3} ms");
}
