using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;

namespace Grimoire.Server.IntegrationTests.Playtesting.Game;

/// <summary>A walk's end state and its trace: one line per applied action and per AI advance.</summary>
internal sealed record PlaytestWalkResult(PlaytestSessionState Final, ImmutableArray<string> Trace, ImmutableArray<PlaytestAdvance> Advances);

/// <summary>
/// Plays a session the way the transport does: the AI advances with the production budget, a
/// budget stop continues, and at each human choice a seeded stand-in for the human picks one
/// of <c>p1</c>'s published actions and fills its inputs only from published options. The
/// stand-in ranks actions by <c>SeededRank.Compute(seed, "human", step, actionId)</c> and
/// options the same way with the input key and option identifier appended.
/// </summary>
internal sealed class PlaytestWalker(IPlaytestSession session)
{
    /// <summary>
    /// Applied actions after which a walk stops: long enough that the walks together reach AI
    /// attacks, blocks, and a commander's return, short enough that they stay fast.
    /// </summary>
    public const int ActionLimit = 300;

    public PlaytestWalkResult Walk(PlaytestSessionState start, int actionLimit = ActionLimit)
    {
        ArgumentNullException.ThrowIfNull(start);
        var state = start;
        var trace = ImmutableArray.CreateBuilder<string>();
        var advances = ImmutableArray.CreateBuilder<PlaytestAdvance>();
        var humanStep = 0L;
        while (state.ActionLog.Count < actionLimit)
        {
            var before = state.ActionLog.Count;
            var advance = session.AdvanceAi(state, PlaytestStopReasons.StepBudget);
            advances.Add(advance);
            state = advance.State;
            TraceEntries(state, before, trace);
            trace.Add(string.Create(CultureInfo.InvariantCulture, $"advance|{advance.StopReason}|{advance.Steps}|{advance.Failure?.Code ?? "none"}|{state.StateHash}"));
            if (advance.StopReason == PlaytestStopReasons.BudgetExhausted)
            {
                continue;
            }

            if (advance.StopReason != PlaytestStopReasons.HumanChoice)
            {
                break;
            }

            var view = session.View(state);
            var (actionId, input) = ChooseHuman(state.Table.Seed, humanStep++, view.LegalActions);
            var applied = session.ApplyHumanAction(state, actionId, input);
            Assert.True(applied.IsSuccess, $"{actionId}: {applied.Error?.Code}");
            before = state.ActionLog.Count;
            state = applied.Value;
            TraceEntries(state, before, trace);
        }

        return new PlaytestWalkResult(state, trace.ToImmutable(), advances.ToImmutable());
    }

    /// <summary>The stand-in human's choice: the lowest-ranked action and an input from its options.</summary>
    public static (string ActionId, RulesMap Input) ChooseHuman(string seed, long step, ImmutableArray<PlaytestActionView> actions)
    {
        Assert.False(actions.IsDefaultOrEmpty);
        var action = actions.MinBy(action => SeededRank.Compute(seed, "human", step, action.Id), StringComparer.Ordinal)!;
        var entries = action.Inputs
            .Where(static input => !input.Options.IsDefaultOrEmpty)
            .Select(input => KeyValuePair.Create(input.Key, Fill(seed, step, action.Id, input)));
        return (action.Id, RulesValue.Map(entries));
    }

    /// <summary>
    /// A single-value input gets its lowest-ranked option. A list input takes options in rank
    /// order, skipping one that names an object already chosen, up to its maximum and at least
    /// its minimum; a subset input keeps an option only when its rank starts below <c>8</c>.
    /// </summary>
    private static RulesValue Fill(string seed, long step, string actionId, ActionInput input)
    {
        var ranked = input.Options
            .OrderBy(option => SeededRank.Compute(seed, "human", step, actionId, input.Key, option.Id), StringComparer.Ordinal)
            .ToImmutableArray();
        if (ListObjects(input.Kind) is not { } objectsOf)
        {
            return ranked[0].Value;
        }

        var max = input.Max ?? ranked.Length;
        var min = input.Min ?? 0;
        var chosen = new List<ActionInputOption>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        void Take(ActionInputOption option)
        {
            var objects = objectsOf(option);
            if (chosen.Count < max && !chosen.Contains(option) && !objects.Any(used.Contains))
            {
                chosen.Add(option);
                used.UnionWith(objects);
            }
        }

        foreach (var option in ranked)
        {
            if (min == max || SeededRank.Compute(seed, "human", step, actionId, input.Key, option.Id)[0] < '8')
            {
                Take(option);
            }
        }

        foreach (var option in ranked.TakeWhile(_ => chosen.Count < min))
        {
            Take(option);
        }

        return RulesValue.List(chosen.Select(static option => option.Value));
    }

    private static Func<ActionInputOption, ImmutableArray<string>>? ListObjects(string kind) => kind switch
    {
        "object_ids" => static option => [option.Id],
        "attackers" => static option => [Text(option, "attacker_id")],
        "blockers" => static option => [Text(option, "blocker_id"), Text(option, "attacker_id")],
        _ => null,
    };

    private static string Text(ActionInputOption option, string key) =>
        option.Value is RulesMap map && map.Entries.TryGetValue(key, out var value) && value is RulesText text ? text.Value : option.Id;

    /// <summary>One trace line per new log entry: who acted, the decision with its logged reason, and both hashes.</summary>
    private static void TraceEntries(PlaytestSessionState state, int from, ImmutableArray<string>.Builder trace)
    {
        for (var index = from; index < state.ActionLog.Count; index++)
        {
            var entry = state.ActionLog[index];
            trace.Add(string.Join(
                '|',
                entry.Index.ToString(CultureInfo.InvariantCulture),
                entry.PlayerId,
                entry.ActionId,
                entry.ActionType,
                PlaytestGameFixtures.Canonical(entry.EngineInput),
                PlaytestGameFixtures.Canonical(entry.Public),
                entry.StateHashBefore,
                entry.StateHashAfter));
        }
    }
}
