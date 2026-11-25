using System.Collections.Immutable;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// One redacted action-log entry. Public metadata is visible to every viewer; private
/// metadata only to the seat it is keyed by.
/// </summary>
/// <param name="Index">The zero-based position in the log.</param>
/// <param name="PlayerId">The acting seat.</param>
/// <param name="ActionId">The legal action identifier.</param>
/// <param name="ActionType">The action type.</param>
/// <param name="StateHashBefore">The public state hash before the action.</param>
/// <param name="StateHashAfter">The public state hash after the action.</param>
/// <param name="EngineInput">The mapped input passed to the engine; never shown to a viewer.</param>
/// <param name="Public">Metadata every viewer sees.</param>
/// <param name="PrivateByPlayerId">Metadata only the keyed seat sees.</param>
internal sealed record ActionLogEntry(
    int Index,
    string PlayerId,
    string ActionId,
    string ActionType,
    string StateHashBefore,
    string StateHashAfter,
    RulesMap EngineInput,
    RulesMap Public,
    ImmutableSortedDictionary<string, RulesMap> PrivateByPlayerId)
{
    /// <summary>The entry as <paramref name="viewerPlayerId"/> sees it; null is a public viewer.</summary>
    public ActionLogEntryView View(string? viewerPlayerId)
    {
        var visible = viewerPlayerId is not null && PrivateByPlayerId.TryGetValue(viewerPlayerId, out var own)
            ? own
            : RulesValue.EmptyMap;
        return new ActionLogEntryView(Index, PlayerId, ActionId, ActionType, StateHashBefore, StateHashAfter, Public, visible);
    }
}

/// <summary>A viewer's copy of an action-log entry.</summary>
internal sealed record ActionLogEntryView(
    int Index,
    string PlayerId,
    string ActionId,
    string ActionType,
    string StateHashBefore,
    string StateHashAfter,
    RulesMap Public,
    RulesMap Private);

/// <summary>A legal action as its seat sees it.</summary>
/// <param name="Id">The legal action identifier.</param>
/// <param name="PlayerId">The seat the action belongs to.</param>
/// <param name="Type">The action type.</param>
/// <param name="Args">The action's bound arguments.</param>
/// <param name="InputKeys">The input keys the action declares.</param>
/// <param name="Inputs">The published inputs with their options.</param>
/// <param name="Costs">The published costs.</param>
/// <param name="ObjectName">The name of the object the action is about, when the seat can see it.</param>
internal sealed record PlaytestActionView(
    string Id,
    string PlayerId,
    string Type,
    RulesMap Args,
    ImmutableArray<string> InputKeys,
    ImmutableArray<ActionInput> Inputs,
    ImmutableArray<ActionCostRequest> Costs,
    string? ObjectName);

/// <summary>The stop reasons of AI advancement.</summary>
internal static class PlaytestStopReasons
{
    public const string HumanChoice = "human_choice";
    public const string GameOver = "game_over";
    public const string NoLegalActions = "no_legal_actions";
    public const string BudgetExhausted = "budget_exhausted";
    public const string AiFailed = "ai_failed";

    /// <summary>The AI step budget of one human command or one continue.</summary>
    public const int StepBudget = 25;
}

/// <summary>The status tokens of a session.</summary>
internal static class PlaytestSessionStatuses
{
    public const string Waiting = "waiting";
    public const string Finished = "finished";
}

/// <summary>
/// One session's immutable state: its inputs, the current game, the redacted log, the bound
/// actions replay needs, and the last AI stop reason. The game never leaves the store entry;
/// every read model comes from the <c>p1</c> projection.
/// </summary>
/// <param name="Table">The immutable session inputs.</param>
/// <param name="Game">The current game.</param>
/// <param name="ActionLog">The redacted action log.</param>
/// <param name="BoundActions">Every applied engine action, in order, for replay.</param>
/// <param name="LastStopReason">The last AI stop reason, or null before any AI advancement.</param>
internal sealed record PlaytestSessionState(
    PlaytestTable Table,
    GameState Game,
    ImmutableList<ActionLogEntry> ActionLog,
    ImmutableList<GameAction> BoundActions,
    string? LastStopReason) : IPlaytestStoredState
{
    public string StateHash => Game.StateHash;

    public string SessionFingerprint => Table.SessionFingerprint;

    public string AiPolicyVersion => Table.AiPolicyVersion;

    public string CapabilityVersion => Table.Bundle.Capabilities?.Version ?? string.Empty;

    /// <summary><c>waiting</c> or <c>finished</c>.</summary>
    public string Status => Game.Status == GameStatus.Finished ? PlaytestSessionStatuses.Finished : PlaytestSessionStatuses.Waiting;

    /// <summary>
    /// Prints only the status, the last stop reason, and the log length: the game, the seed,
    /// and the decks never reach a string by accident.
    /// </summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Status = ").Append(Status)
            .Append(", LastStopReason = ").Append(LastStopReason)
            .Append(", ActionCount = ").Append(ActionLog.Count);
        return true;
    }
}

/// <summary>The <c>p1</c> read model of a session.</summary>
internal sealed record PlaytestPlayerView(
    string Status,
    string SessionFingerprint,
    string StateHash,
    string? StopReason,
    GameView Table,
    ImmutableArray<PlaytestActionView> LegalActions,
    ImmutableArray<ActionLogEntryView> ActionLog);

/// <summary>The only input an AI policy sees: one AI seat's viewer-scoped context.</summary>
internal sealed record PlaytestAiDecisionContext(
    string PlayerId,
    string SessionFingerprint,
    string Seed,
    RulesMap PolicySettings,
    GameView Table,
    ImmutableArray<PlaytestActionView> LegalActions,
    ImmutableArray<ActionLogEntryView> ActionLog)
{
    /// <summary>Prints only the seat and the number of legal actions: never the seed or the view.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("PlayerId = ").Append(PlayerId)
            .Append(", LegalActionCount = ").Append(LegalActions.IsDefault ? 0 : LegalActions.Length);
        return true;
    }
}

/// <summary>One AI decision.</summary>
/// <param name="PlayerId">The deciding seat.</param>
/// <param name="ActionId">The chosen legal action.</param>
/// <param name="Reason">The score table's reason token.</param>
/// <param name="Score">The score.</param>
/// <param name="InputArgs">The derived input for the action's inputs.</param>
internal sealed record PlaytestAiDecision(
    string PlayerId,
    string ActionId,
    string Reason,
    long Score,
    RulesMap InputArgs);

/// <summary>
/// The deterministic opponent policy. It accepts only the viewer-scoped context; it has no
/// overload that takes a game state.
/// </summary>
internal interface IPlaytestOpponentPolicy
{
    RulesResult<PlaytestAiDecision> Choose(PlaytestAiDecisionContext context);
}

/// <summary>The result of advancing the AI seats.</summary>
/// <param name="State">The state after the applied steps; an AI failure keeps every step before it.</param>
/// <param name="StopReason">One of <see cref="PlaytestStopReasons"/>.</param>
/// <param name="Steps">The AI steps applied.</param>
/// <param name="Failure">The rules error of an <c>ai_failed</c> stop; null otherwise.</param>
internal sealed record PlaytestAdvance(
    PlaytestSessionState State,
    string StopReason,
    int Steps,
    RulesError? Failure);

/// <summary>
/// The session port over the rules engine. Every method is pure over its inputs; the human
/// always acts and views as <c>p1</c>.
/// </summary>
internal interface IPlaytestSession
{
    /// <summary>A new game from the table's bundle, seats, and seed, with an empty log.</summary>
    RulesResult<PlaytestSessionState> Start(PlaytestTable table);

    /// <summary>The <c>p1</c> read model.</summary>
    PlaytestPlayerView View(PlaytestSessionState state);

    /// <summary>The viewer-scoped AI context of <paramref name="playerId"/>; null unless it is an AI seat.</summary>
    PlaytestAiDecisionContext? AiDecisionContext(PlaytestSessionState state, string playerId);

    /// <summary>
    /// Resolves <paramref name="actionId"/> against <c>p1</c>'s current legal actions and binds
    /// the mapped <paramref name="input"/> (check 5). Applies nothing.
    /// </summary>
    RulesResult<GameAction> BindHumanAction(PlaytestSessionState state, string actionId, RulesMap input);

    /// <summary>
    /// Applies <c>p1</c>'s action through the engine's untrusted boundary with the state's own
    /// hash (check 7), and appends the log entry and the bound action.
    /// </summary>
    RulesResult<PlaytestSessionState> ApplyHumanAction(PlaytestSessionState state, string actionId, RulesMap input);

    /// <summary>Advances the AI seats until a human choice, the end of the game, no legal action, the budget, or an AI failure.</summary>
    PlaytestAdvance AdvanceAi(PlaytestSessionState state, int stepBudget);

    /// <summary>
    /// Replays the session's bound actions from its inputs and checks every retained state
    /// hash; the result equals <paramref name="state"/>'s game when replay succeeds.
    /// </summary>
    RulesResult<GameState> Replay(PlaytestSessionState state);
}
