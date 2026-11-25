namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>The job states, as stored in <c>grimoire_operations.jobs.state</c>.</summary>
public static class JobStates
{
    public const string Available = "available";
    public const string Scheduled = "scheduled";
    public const string Executing = "executing";
    public const string Retryable = "retryable";
    public const string Completed = "completed";
    public const string Discarded = "discarded";
    public const string Cancelled = "cancelled";
}

/// <summary>One recorded attempt failure: the attempt, when it was recorded (UTC), and the bounded error.</summary>
public sealed record JobError(int Attempt, DateTimeOffset At, string Error);

/// <summary>
/// One <c>grimoire_operations.jobs</c> row as other features see it. <see cref="Id"/> is the
/// job identity a job summary reports, and <see cref="Args"/> is the stored JSON payload.
/// Timestamps are UTC.
/// </summary>
public sealed record JobSummary(
    long Id,
    string Kind,
    string Queue,
    string State,
    int Attempt,
    int MaxAttempts,
    string Args,
    int ArgsVersion,
    string? UniqueKey,
    IReadOnlyList<JobError> Errors,
    DateTimeOffset InsertedAt,
    DateTimeOffset ScheduledAt,
    DateTimeOffset? AttemptedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? CancelledAt,
    DateTimeOffset? DiscardedAt,
    string? AttemptedBy);

/// <summary>
/// A job kind: its name (for example <c>catalog.refresh</c>), the queue that runs it one at a
/// time, the argument version its handler accepts, and the attempts it gets.
/// </summary>
/// <param name="Kind">The stored <c>kind</c>.</param>
/// <param name="Queue">The stored <c>queue</c>; each queue runs one job at a time.</param>
/// <param name="ArgsVersion">The only <c>args_version</c> the handler accepts; any other cancels the job.</param>
/// <param name="AdministratorRecovery">
/// Whether administrator retry and cancel (<see cref="IJobRecovery"/>) and the stale scan apply
/// to the kind. The Catalog feature sets it for <c>catalog.refresh</c> and
/// <c>catalog.pricing_refresh</c>; every other kind answers as not found.
/// </param>
/// <param name="MaxAttempts">The attempts a new job gets.</param>
/// <param name="RedactPayload">
/// Whether the kind's arguments and partition key name something only its own feature may
/// see. <see cref="IJobReader"/> then reports both as <see cref="RedactedValue"/>, so job
/// listings in the console and the operator commands never show them.
/// </param>
public sealed record JobKind(
    string Kind,
    string Queue,
    int ArgsVersion = 1,
    bool AdministratorRecovery = false,
    int MaxAttempts = 5,
    bool RedactPayload = false)
{
    /// <summary>What <see cref="IJobReader"/> reports for a redacted kind's arguments and partition key.</summary>
    public const string RedactedValue = "[redacted]";
}
