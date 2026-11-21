using System.Globalization;

namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The <c>jobs</c> subcommands.</summary>
public enum CatalogJobsAction
{
    List,
    Retry,
    Cancel,
    RunSchedule
}

/// <summary>
/// The <c>jobs</c> arguments: <c>list [--queue &lt;queue&gt;] [--state &lt;state&gt;]</c>,
/// <c>retry &lt;id&gt;</c>, <c>cancel &lt;id&gt;</c>, or <c>run-schedule &lt;name&gt;</c>. A state
/// must be one of the seven job states; an id must be a positive integer; a schedule name is
/// one token, checked against the registered schedules when the command runs.
/// </summary>
public sealed record CatalogJobsArguments(
    CatalogJobsAction Action,
    long? JobId,
    string? Queue,
    string? State,
    string? ScheduleName = null)
{
    public const string QueueOption = "--queue";
    public const string StateOption = "--state";

    /// <summary>The job states a <c>--state</c> filter may name.</summary>
    public static IReadOnlyList<string> States { get; } =
        ["available", "scheduled", "executing", "retryable", "completed", "discarded", "cancelled"];

    private const string Usage =
        "jobs accepts list [--queue <queue>] [--state <state>], retry <id>, cancel <id>, or run-schedule <name>.";

    public static bool TryParse(IReadOnlyList<string> arguments, out CatalogJobsArguments parsed, out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        parsed = new CatalogJobsArguments(CatalogJobsAction.List, null, null, null);
        if (arguments.Count == 0)
        {
            error = Usage;
            return false;
        }

        switch (arguments[0])
        {
            case "list":
                return TryParseList(arguments, out parsed, out error);
            case "run-schedule":
                if (arguments.Count != 2 || string.IsNullOrWhiteSpace(arguments[1]) || arguments[1].StartsWith('-'))
                {
                    error = "jobs run-schedule requires one schedule name.";
                    return false;
                }

                parsed = new CatalogJobsArguments(CatalogJobsAction.RunSchedule, null, null, null, arguments[1]);
                error = null;
                return true;
            case "retry" or "cancel":
                var action = arguments[0] == "retry" ? CatalogJobsAction.Retry : CatalogJobsAction.Cancel;
                if (arguments.Count != 2 ||
                    !long.TryParse(arguments[1], NumberStyles.None, CultureInfo.InvariantCulture, out var jobId) ||
                    jobId <= 0)
                {
                    error = $"jobs {arguments[0]} requires one job id, a positive integer.";
                    return false;
                }

                parsed = new CatalogJobsArguments(action, jobId, null, null);
                error = null;
                return true;
            default:
                error = Usage;
                return false;
        }
    }

    private static bool TryParseList(IReadOnlyList<string> arguments, out CatalogJobsArguments parsed, out string? error)
    {
        string? queue = null;
        string? state = null;
        parsed = new CatalogJobsArguments(CatalogJobsAction.List, null, null, null);
        for (var index = 1; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var separator = argument.IndexOf('=', StringComparison.Ordinal);
            var option = separator < 0 ? argument : argument[..separator];
            if (option is not (QueueOption or StateOption))
            {
                error = Usage;
                return false;
            }

            string? value = separator >= 0
                ? argument[(separator + 1)..]
                : index + 1 < arguments.Count && !arguments[index + 1].StartsWith("--", StringComparison.Ordinal)
                    ? arguments[++index]
                    : null;
            if (string.IsNullOrWhiteSpace(value))
            {
                error = $"{option} requires a value.";
                return false;
            }

            if (option == StateOption)
            {
                if (!States.Contains(value, StringComparer.Ordinal))
                {
                    error = $"{StateOption} must be one of {string.Join(", ", States)}.";
                    return false;
                }

                state = value;
            }
            else
            {
                queue = value;
            }
        }

        parsed = new CatalogJobsArguments(CatalogJobsAction.List, null, queue, state);
        error = null;
        return true;
    }
}

/// <summary>
/// The <c>jobs</c> one-shot mode's work (design Decision 12), run after the target-database
/// guard has opened the write gate: <c>list</c> prints recent jobs of every kind, newest first,
/// at most 50; <c>retry</c> and <c>cancel</c> apply the console's recovery with actor
/// <c>cli</c> to catalog and pricing refresh jobs only; <c>run-schedule</c> fires one registered
/// schedule now and reports the job a worker queued or reused for it.
/// </summary>
public interface ICatalogJobsCommand
{
    /// <summary>
    /// Runs the subcommand; returns <c>0</c> on success, <c>2</c> when the job is ineligible,
    /// missing, or of any other kind or the schedule is unknown, and <c>1</c> when no worker
    /// ran a schedule fire within the wait.
    /// </summary>
    Task<int> RunAsync(CatalogJobsArguments arguments, TextWriter output, TextWriter errorOutput, CancellationToken cancellationToken);
}
