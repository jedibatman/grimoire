using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Properties.Determinism;

/// <summary>A reviewed kind of listed legal action that may fail to apply: its action type, the error, and why.</summary>
internal sealed record ReviewedApplyException(string ActionType, string ErrorCode, string Reason);

/// <summary>One seed's application survey: how many listed actions applied, the unreviewed failures, and the reviewed ones by entry.</summary>
internal sealed record ApplicationSurvey(int Applied, ImmutableArray<string> Unreviewed, ImmutableDictionary<ReviewedApplyException, int> Reviewed);

/// <summary>
/// At every state of 32 seeded walks, every legal action listed for every seat, with its inputs
/// filled from its published options by the walker, applies through the untrusted boundary, apart
/// from the reviewed exceptions below.
/// </summary>
public sealed class LegalActionApplicationTests
{
    /// <summary>
    /// The reviewed exceptions, matched by action type and error code. Keep this list small: an entry
    /// needs review, a reason the engine may list an action that cannot apply, and at least one seed
    /// that observes it. It is empty because every action listed at every state of the 32 fixture
    /// walks applies.
    /// </summary>
    internal static readonly ImmutableArray<ReviewedApplyException> ReviewedExceptions = [];

    private static readonly ConcurrentDictionary<int, Lazy<ApplicationSurvey>> Surveys = new();

    public static TheoryData<int> Seeds => DeterminismWalks.Seeds;

    [Theory]
    [MemberData(nameof(Seeds))]
    public void EveryListedLegalActionAppliesApartFromReviewedExceptions(int seed)
    {
        var survey = Survey(seed);

        // Every state but the last offers at least the action its walk took.
        Assert.True(survey.Applied >= DeterminismWalks.Trace(seed).Walk.Log.Length);
        Assert.True(survey.Unreviewed.IsEmpty, string.Join(Environment.NewLine, survey.Unreviewed));
    }

    [Fact]
    public void EveryReviewedExceptionIsObservedByAWalk()
    {
        var observed = Enumerable.Range(1, DeterminismWalks.SeedCount)
            .SelectMany(static seed => Survey(seed).Reviewed.Keys)
            .ToHashSet();

        Assert.Empty(ReviewedExceptions.Where(entry => !observed.Contains(entry)));
    }

    private static ApplicationSurvey Survey(int seed) =>
        Surveys.GetOrAdd(seed, static key => new Lazy<ApplicationSurvey>(() => Run(DeterminismWalks.Trace(key)))).Value;

    private static ApplicationSurvey Run(WalkTrace trace)
    {
        var applied = 0;
        var unreviewed = ImmutableArray.CreateBuilder<string>();
        var reviewed = ImmutableDictionary.CreateBuilder<ReviewedApplyException, int>();
        for (var index = 0; index < trace.States.Length; index++)
        {
            var game = trace.States[index];
            foreach (var playerId in game.TurnOrder)
            {
                var viewer = Viewer.Seat(playerId);
                foreach (var action in RulesEngine.LegalActions(game, playerId, viewer))
                {
                    var result = RulesEngine.ApplyLegalAction(game, playerId, viewer, action.Id, game.StateHash, trace.Walker.ChooseInputs(index, action));
                    if (result.IsSuccess)
                    {
                        applied++;
                        continue;
                    }

                    if (ReviewedExceptions.FirstOrDefault(entry => entry.ActionType == action.Type && entry.ErrorCode == result.Error.Code) is { } entry)
                    {
                        reviewed[entry] = reviewed.GetValueOrDefault(entry) + 1;
                        continue;
                    }

                    unreviewed.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"seed {trace.Seed} state {index} {playerId} {action.Id} ({action.Type}): {result.Error.Code}"));
                }
            }
        }

        return new ApplicationSurvey(applied, unreviewed.ToImmutable(), reviewed.ToImmutable());
    }
}
