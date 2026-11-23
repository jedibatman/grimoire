using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Scenarios;

/// <summary>The closed set of scenario failure codes.</summary>
public static class ScenarioErrorCodes
{
    /// <summary>The scenario's creation inputs did not make a game; the rules error says why.</summary>
    public const string GameNotCreated = "game_not_created";

    /// <summary>A scripted action failed; the error names the action and carries the rules error.</summary>
    public const string ActionFailed = "action_failed";

    /// <summary>
    /// The replay of a run that succeeded live failed; the error carries the replay's rules error
    /// and the index of the action it failed on.
    /// </summary>
    public const string ReplayFailed = "replay_failed";

    /// <summary>Every code in the set.</summary>
    public static readonly ImmutableSortedSet<string> All = SortedKeyed.SetFrom([GameNotCreated, ActionFailed, ReplayFailed]);
}

/// <summary>
/// A scenario failure: a code from <see cref="ScenarioErrorCodes"/>, the zero-based index and
/// identifier of the scripted action involved, and the rules error behind it.
/// </summary>
public sealed record ScenarioError
{
    internal ScenarioError(string code) => Code = code;

    /// <summary>The snake_case failure code.</summary>
    public string Code { get; }

    /// <summary>The zero-based index of the scripted action involved; null when no action was involved.</summary>
    public long? ActionIndex { get; internal init; }

    /// <summary>The identifier of the scripted action that failed; null for an empty action slot.</summary>
    public string? ActionId { get; internal init; }

    /// <summary>The rules error behind the failure.</summary>
    public RulesError? RulesError { get; internal init; }
}

/// <summary>The outcome of <see cref="Scenario.Run"/>: a summary, or a <see cref="ScenarioError"/>.</summary>
public sealed record ScenarioResult
{
    private ScenarioResult(ScenarioSummary? summary, ScenarioError? error)
    {
        Summary = summary;
        Error = error;
    }

    /// <summary>True when the scenario ran and <see cref="Summary"/> holds its summary.</summary>
    [MemberNotNullWhen(true, nameof(Summary))]
    [MemberNotNullWhen(false, nameof(Error))]
    public bool IsSuccess => Error is null;

    /// <summary>The summary; null when the scenario failed.</summary>
    public ScenarioSummary? Summary { get; }

    /// <summary>The failure; null when the scenario ran.</summary>
    public ScenarioError? Error { get; }

    internal static ScenarioResult Success(ScenarioSummary summary) => new(summary, null);

    internal static ScenarioResult Failure(ScenarioError error) => new(null, error);
}
