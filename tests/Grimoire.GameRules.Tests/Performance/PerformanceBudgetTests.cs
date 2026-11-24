using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Performance;

/// <summary>
/// The Decision 13 performance budgets. They are explicit facts, measured on demand by one command:
/// <c>dotnet test --project tests/Grimoire.GameRules.Tests -c Release --explicit only --parallel none
/// --max-threads 1 --show-live-output on --output detailed --filter-namespace '*Performance*'</c>.
/// Each workload runs <see cref="PerformanceWalks.WarmupIterations"/> warm-up iterations before it
/// is measured. The replay budget holds for every repetition, so it is asserted on the slowest one.
/// </summary>
public sealed class PerformanceBudgetTests(ITestOutputHelper output)
{
    private const double NewGameP95BudgetMilliseconds = 25;
    private const double StepP95BudgetMilliseconds = 5;
    private const double ReplayBudgetMilliseconds = 2_000;
    private const int NewGameRepetitions = 200;
    private const int StepRepetitions = 3;
    private const int ReplayRepetitions = 10;

    [Fact(Explicit = true)]
    public void NewGameWithFourHundredCardSeatsStaysWithinItsBudget()
    {
        Assert.All(PerformanceWalks.Seats, static seat => Assert.Equal(100, seat.Library.Length + seat.Commanders.Length));
        for (var iteration = 0; iteration < PerformanceWalks.WarmupIterations; iteration++)
        {
            CreateTimed(iteration);
        }

        var samples = Enumerable.Range(0, NewGameRepetitions).Select(CreateTimed).ToArray();

        var p95 = PerformanceWalks.Percentile(samples, 95);
        Report("NewGame, four 100-card seats", samples, p95, NewGameP95BudgetMilliseconds);
        Assert.True(p95 <= NewGameP95BudgetMilliseconds, $"NewGame p95 {p95:F3} ms exceeds {NewGameP95BudgetMilliseconds} ms.");
    }

    [Fact(Explicit = true)]
    public void ADecisionStepInGamesWithUpToTwoThousandEventsStaysWithinItsBudget()
    {
        var walks = PerformanceWalks.Kept;
        ReportWalks(walks);
        for (var iteration = 0; iteration < PerformanceWalks.WarmupIterations; iteration++)
        {
            _ = StepPass(walks[0]);
        }

        var samples = new List<double>();
        for (var repetition = 0; repetition < StepRepetitions; repetition++)
        {
            foreach (var walk in walks)
            {
                samples.AddRange(StepPass(walk));
            }
        }

        var p95 = PerformanceWalks.Percentile(samples, 95);
        Report("Decision step (LegalActions, ApplyLegalAction, first seat's View)", samples, p95, StepP95BudgetMilliseconds);
        Assert.True(p95 <= StepP95BudgetMilliseconds, $"Decision step p95 {p95:F3} ms exceeds {StepP95BudgetMilliseconds} ms.");
    }

    [Fact(Explicit = true)]
    public void ReplayingOneThousandActionsFromNewGameStaysWithinItsBudget()
    {
        var walk = PerformanceWalks.Kept[0];
        ReportWalks([walk]);
        var replay = RulesEngine.ReplayFromGame(walk.Start, BoundActions(walk, PerformanceWalks.MinimumActions));
        var expectedHash = walk.Walk.Log[PerformanceWalks.MinimumActions - 1].ExpectedStateHash;
        double ReplayTimed()
        {
            var start = Stopwatch.GetTimestamp();
            var result = RulesEngine.Replay(replay, PerformanceWalks.Bundle);
            var elapsed = PerformanceWalks.MillisecondsSince(start);
            Assert.True(result.IsSuccess, result.Error?.Code);
            Assert.Equal(expectedHash, result.Value.StateHash);
            return elapsed;
        }

        for (var iteration = 0; iteration < PerformanceWalks.WarmupIterations; iteration++)
        {
            _ = ReplayTimed();
        }

        var samples = Enumerable.Range(0, ReplayRepetitions).Select(_ => ReplayTimed()).ToArray();

        var max = samples.Max();
        Report($"Replay of {replay.Actions.Length} actions from NewGame (budget on the max)", samples, max, ReplayBudgetMilliseconds);
        Assert.True(max <= ReplayBudgetMilliseconds, $"Replay max {max:F3} ms exceeds {ReplayBudgetMilliseconds} ms.");
    }

    private static double CreateTimed(int iteration)
    {
        var seed = "perf-new-game-" + iteration.ToString(CultureInfo.InvariantCulture);
        var start = Stopwatch.GetTimestamp();
        var result = RulesEngine.NewGame(PerformanceWalks.Bundle, Format.Commander, PerformanceWalks.Seats, seed);
        var elapsed = PerformanceWalks.MillisecondsSince(start);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return elapsed;
    }

    /// <summary>
    /// Times each logged step whose game has at most <see cref="PerformanceWalks.MinimumEvents"/>
    /// events: the acting seat's legal actions, applying the logged choice through the untrusted
    /// boundary, and the first seat's view of the result.
    /// </summary>
    private static List<double> StepPass(PerformanceWalk walk)
    {
        var samples = new List<double>();
        var game = walk.Start;
        var firstSeat = Viewer.Seat(game.TurnOrder[0]);
        foreach (var step in walk.Walk.Log)
        {
            if (game.Events.Count > PerformanceWalks.MinimumEvents)
            {
                break;
            }

            var viewer = Viewer.Seat(step.PlayerId);
            var start = Stopwatch.GetTimestamp();
            var actions = RulesEngine.LegalActions(game, step.PlayerId, viewer);
            var result = RulesEngine.ApplyLegalAction(game, step.PlayerId, viewer, step.ActionId, game.StateHash, step.Args);
            var view = result.IsSuccess ? RulesEngine.View(result.Value, firstSeat) : null;
            samples.Add(PerformanceWalks.MillisecondsSince(start));

            Assert.True(result.IsSuccess, $"step {step.Index} {step.ActionId}: {result.Error?.Code}");
            Assert.NotEmpty(actions);
            GC.KeepAlive(view);
            game = result.Value;
            Assert.Equal(step.ExpectedStateHash, game.StateHash);
        }

        return samples;
    }

    /// <summary>The trusted actions the first <paramref name="count"/> logged steps bind to.</summary>
    private static ImmutableArray<GameAction> BoundActions(PerformanceWalk walk, int count)
    {
        var actions = ImmutableArray.CreateBuilder<GameAction>(count);
        var game = walk.Start;
        foreach (var step in walk.Walk.Log.Take(count))
        {
            var bound = RulesEngine.BindLegalAction(game, step.PlayerId, Viewer.Seat(step.PlayerId), step.ActionId, game.StateHash, step.Args);
            Assert.True(bound.IsSuccess, $"step {step.Index} {step.ActionId}: {bound.Error?.Code}");
            var applied = RulesEngine.ApplyAction(game, bound.Value);
            Assert.True(applied.IsSuccess, $"step {step.Index} {step.ActionId}: {applied.Error?.Code}");
            actions.Add(bound.Value);
            game = applied.Value;
        }

        Assert.Equal(count, actions.Count);
        return actions.MoveToImmutable();
    }

    private void ReportWalks(ImmutableArray<PerformanceWalk> walks)
    {
        output.WriteLine($"Seeds drawn: {PerformanceWalks.SeedsDrawn}; kept walks: " + string.Join(
            "; ",
            walks.Select(static walk => string.Create(
                CultureInfo.InvariantCulture,
                $"#{walk.SeedIndex} ({walk.GameSeed}, {walk.WalkSeed}) {walk.Walk.Log.Length} actions, {walk.Walk.Final.Events.Count} events, status {walk.Walk.Final.Status}"))));
    }

    private void Report(string workload, IReadOnlyCollection<double> samples, double measured, double budget)
    {
        output.WriteLine(PerformanceWalks.Environment());
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{workload}: {PerformanceWalks.Summary(samples)}; measured {measured:F3} ms against {budget} ms ({budget / measured:F1}x headroom); working set {PerformanceWalks.WorkingSet()}"));
    }
}
