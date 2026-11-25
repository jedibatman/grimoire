using System.Collections.Immutable;
using System.Diagnostics;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// The session port over the rules engine. Every method reads an immutable session state and
/// returns a new one; only <see cref="AdvanceAi"/> writes a diagnostic event. The human always
/// acts and views as <c>p1</c>, and every read model comes from a seat projection.
/// </summary>
internal sealed class PlaytestSession(IPlaytestOpponentPolicy policy, ILogger<PlaytestSession> logger) : IPlaytestSession
{
    private const string HumanPlayerId = PlaytestTableVersions.HumanPlayerId;

    private static readonly RulesMap HumanApplied = RulesValue.Map([("result", "applied")]);

    public RulesResult<PlaytestSessionState> Start(PlaytestTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var created = RulesEngine.NewGame(table.Bundle, Format.Commander, table.Seats, table.Seed);
        return created.IsSuccess
            ? RulesResult.Success(new PlaytestSessionState(table, created.Value, [], [], null))
            : RulesResult.Failure<PlaytestSessionState>(created.Error);
    }

    public PlaytestPlayerView View(PlaytestSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var game = state.Game;
        var table = RulesEngine.View(game, Viewer.Seat(HumanPlayerId));
        return new PlaytestPlayerView(
            state.Status,
            state.SessionFingerprint,
            game.StateHash,
            state.LastStopReason,
            table,
            PlaytestActionViews.Of(LegalActions(game, HumanPlayerId), table),
            LogFor(state, HumanPlayerId));
    }

    public PlaytestAiDecisionContext? AiDecisionContext(PlaytestSessionState state, string playerId)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(playerId);
        return IsAiSeat(state.Table, playerId) ? Context(state, playerId, LegalActions(state.Game, playerId)) : null;
    }

    public RulesResult<GameAction> BindHumanAction(PlaytestSessionState state, string actionId, RulesMap input)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(actionId);
        ArgumentNullException.ThrowIfNull(input);
        var game = state.Game;
        input = WithoutAbsentChoices(game, actionId, input);

        // The engine resolves the identifier and refuses an engine-bound, duplicate, or undeclared key.
        var bound = RulesEngine.BindLegalAction(game, HumanPlayerId, Viewer.Seat(HumanPlayerId), actionId, game.StateHash, input.Entries);
        if (!bound.IsSuccess || PlaytestChoiceCheck.Accepts(bound.Value.Inputs, input))
        {
            return bound;
        }

        // A value outside the published options, or a missing required choice: the engine's
        // own transition names the reason. An engine that would still accept the value is
        // refused as an unexpected argument, so only published options ever bind.
        var tried = RulesEngine.ApplyAction(game, bound.Value);
        return RulesResult.Failure<GameAction>(tried.IsSuccess
            ? PlaytestRulesErrors.UnexpectedActionArgs(game, HumanPlayerId, actionId)
            : tried.Error);
    }

    public RulesResult<PlaytestSessionState> ApplyHumanAction(PlaytestSessionState state, string actionId, RulesMap input)
    {
        ArgumentNullException.ThrowIfNull(state);
        var bound = BindHumanAction(state, actionId, input);
        if (!bound.IsSuccess)
        {
            return RulesResult.Failure<PlaytestSessionState>(bound.Error);
        }

        var game = state.Game;
        input = WithoutAbsentChoices(game, actionId, input);
        var applied = RulesEngine.ApplyLegalAction(game, HumanPlayerId, Viewer.Seat(HumanPlayerId), actionId, game.StateHash, input.Entries);
        return applied.IsSuccess
            ? RulesResult.Success(Append(state, bound.Value, input, applied.Value, HumanApplied))
            : RulesResult.Failure<PlaytestSessionState>(applied.Error);
    }

    public PlaytestAdvance AdvanceAi(PlaytestSessionState state, int stepBudget)
    {
        ArgumentNullException.ThrowIfNull(state);
        var started = Stopwatch.GetTimestamp();
        var current = state;
        var steps = 0;
        RulesError? failure = null;
        string stopReason;
        while (true)
        {
            var game = current.Game;
            if (game.Status == GameStatus.Finished)
            {
                stopReason = PlaytestStopReasons.GameOver;
                break;
            }

            if (NextChoice(current) is not { } choice)
            {
                stopReason = PlaytestStopReasons.NoLegalActions;
                break;
            }

            if (choice.Assignment.Controller != PlaytestSeatController.Ai)
            {
                stopReason = PlaytestStopReasons.HumanChoice;
                break;
            }

            if (steps >= stepBudget)
            {
                stopReason = PlaytestStopReasons.BudgetExhausted;
                break;
            }

            var stepped = AiStep(current, choice.Assignment.PlayerId, choice.Actions);
            if (!stepped.IsSuccess)
            {
                stopReason = PlaytestStopReasons.AiFailed;
                failure = stepped.Error;
                break;
            }

            current = stepped.Value;
            steps++;
        }

        DiagnosticEvents.PlaytestAiAdvanced(
            logger,
            stopReason,
            steps,
            state.AiPolicyVersion,
            failure?.Code,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return new PlaytestAdvance(current with { LastStopReason = stopReason }, stopReason, steps, failure);
    }

    public RulesResult<GameState> Replay(PlaytestSessionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var created = RulesEngine.Replay(RulesEngine.ReplayFromGame(state.Game, []), state.Table.Bundle);
        if (!created.IsSuccess)
        {
            return created;
        }

        var game = created.Value;
        if (state.ActionLog.Count != state.BoundActions.Count)
        {
            return RulesResult.Failure<GameState>(PlaytestRulesErrors.StaleGameState(game));
        }

        for (var index = 0; index < state.BoundActions.Count; index++)
        {
            var entry = state.ActionLog[index];
            if (!string.Equals(entry.StateHashBefore, game.StateHash, StringComparison.Ordinal))
            {
                return RulesResult.Failure<GameState>(PlaytestRulesErrors.StaleGameState(game));
            }

            var applied = RulesEngine.ApplyAction(game, state.BoundActions[index]);
            if (!applied.IsSuccess)
            {
                return applied;
            }

            game = applied.Value;
            if (!string.Equals(entry.StateHashAfter, game.StateHash, StringComparison.Ordinal))
            {
                return RulesResult.Failure<GameState>(PlaytestRulesErrors.StaleGameState(game));
            }
        }

        return string.Equals(game.StateHash, state.Game.StateHash, StringComparison.Ordinal)
            ? RulesResult.Success(game)
            : RulesResult.Failure<GameState>(PlaytestRulesErrors.StaleGameState(game));
    }

    /// <summary>One AI decision through the policy and the engine's bind and transition.</summary>
    private RulesResult<PlaytestSessionState> AiStep(PlaytestSessionState state, string playerId, ImmutableArray<GameAction> actions)
    {
        var decided = policy.Choose(Context(state, playerId, actions));
        if (!decided.IsSuccess)
        {
            return RulesResult.Failure<PlaytestSessionState>(decided.Error);
        }

        var decision = decided.Value;
        var game = state.Game;
        var bound = RulesEngine.BindLegalAction(game, playerId, Viewer.Seat(playerId), decision.ActionId, game.StateHash, decision.InputArgs.Entries);
        if (!bound.IsSuccess)
        {
            return RulesResult.Failure<PlaytestSessionState>(bound.Error);
        }

        var applied = RulesEngine.ApplyAction(game, bound.Value);
        if (!applied.IsSuccess)
        {
            return RulesResult.Failure<PlaytestSessionState>(applied.Error);
        }

        var metadata = RulesValue.Map([("actor", "ai"), ("reason", decision.Reason), ("result", "applied")]);
        return RulesResult.Success(Append(state, bound.Value, decision.InputArgs, applied.Value, metadata));
    }

    /// <summary>The next state: the new game, one more log entry, and the bound action replay needs.</summary>
    private static PlaytestSessionState Append(PlaytestSessionState state, GameAction bound, RulesMap input, GameState next, RulesMap metadata)
    {
        var entry = new ActionLogEntry(
            state.ActionLog.Count,
            bound.PlayerId,
            bound.Id,
            bound.Type,
            state.Game.StateHash,
            next.StateHash,
            input,
            metadata,
            ImmutableSortedDictionary<string, RulesMap>.Empty.WithComparers(StringComparer.Ordinal));
        return state with
        {
            Game = next,
            ActionLog = state.ActionLog.Add(entry),
            BoundActions = state.BoundActions.Add(bound),
        };
    }

    /// <summary>
    /// The human's input with an explicit null removed from each optional input the action
    /// declares, so a null choice means the same as no choice. Other keys pass through for
    /// the engine to judge.
    /// </summary>
    private static RulesMap WithoutAbsentChoices(GameState game, string actionId, RulesMap input)
    {
        if (!input.Entries.Values.Any(static value => value is RulesNull))
        {
            return input;
        }

        var action = LegalActions(game, HumanPlayerId).FirstOrDefault(action => string.Equals(action.Id, actionId, StringComparison.Ordinal));
        if (action is null || action.Inputs.IsDefaultOrEmpty)
        {
            return input;
        }

        return RulesValue.Map(input.Entries.Where(entry => !(entry.Value is RulesNull &&
            action.Inputs.Any(declared => !declared.Required && string.Equals(declared.Key, entry.Key, StringComparison.Ordinal)))));
    }

    /// <summary>The first seat, in seat order, with a legal action, and those actions; null when no seat has one.</summary>
    private static (PlaytestSeatAssignment Assignment, ImmutableArray<GameAction> Actions)? NextChoice(PlaytestSessionState state)
    {
        foreach (var assignment in state.Table.Assignments)
        {
            var actions = LegalActions(state.Game, assignment.PlayerId);
            if (!actions.IsEmpty)
            {
                return (assignment, actions);
            }
        }

        return null;
    }

    private static PlaytestAiDecisionContext Context(PlaytestSessionState state, string playerId, ImmutableArray<GameAction> actions)
    {
        var table = RulesEngine.View(state.Game, Viewer.Seat(playerId));
        return new PlaytestAiDecisionContext(
            playerId,
            state.SessionFingerprint,
            state.Table.Seed,
            RulesValue.EmptyMap,
            table,
            PlaytestActionViews.Of(actions, table),
            LogFor(state, playerId));
    }

    private static ImmutableArray<GameAction> LegalActions(GameState game, string playerId) =>
        RulesEngine.LegalActions(game, playerId, Viewer.Seat(playerId));

    private static ImmutableArray<ActionLogEntryView> LogFor(PlaytestSessionState state, string playerId) =>
        [.. state.ActionLog.Select(entry => entry.View(playerId))];

    private static bool IsAiSeat(PlaytestTable table, string playerId) =>
        table.Assignments.Any(assignment =>
            assignment.Controller == PlaytestSeatController.Ai &&
            string.Equals(assignment.PlayerId, playerId, StringComparison.Ordinal));
}
