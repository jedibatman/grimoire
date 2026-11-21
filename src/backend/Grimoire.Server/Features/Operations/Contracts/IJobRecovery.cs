namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// Administrator recovery (design Decision 6). Retry, cancel, and the stale scan apply only
/// to kinds registered with <see cref="JobKind.AdministratorRecovery"/>; a job of any other
/// kind answers as <see cref="JobRecoveryOutcome.NotFound"/>, as a missing job does. Retry and
/// cancel lock the job row before they touch the scheduler, re-check eligibility, and log the
/// actor and outcome; an ineligible job changes nothing and reports its current state.
/// </summary>
public interface IJobRecovery
{
    /// <summary>
    /// A <c>retryable</c> or <c>discarded</c> job becomes <c>available</c>, with
    /// <c>max_attempts</c> raised to at least <c>attempt + 1</c> and its discarded state
    /// cleared; the trigger <c>job-{id}-{attempt+1}</c> is created, or replaces a pending
    /// backoff trigger, to fire now.
    /// </summary>
    Task<JobRecoveryResult> RetryAsync(long jobId, string actor, CancellationToken cancellationToken);

    /// <summary>
    /// An <c>available</c> or <c>scheduled</c> job becomes <c>cancelled</c>, and its trigger is
    /// removed in the same transaction.
    /// </summary>
    Task<JobRecoveryResult> CancelAsync(long jobId, string actor, CancellationToken cancellationToken);

    /// <summary>
    /// The baseline's best-effort stale scan: discards every administrator-recoverable job that
    /// has been <c>executing</c> for longer than <paramref name="executingLongerThan"/>, appending
    /// a stale diagnostic to its errors, and returns the discarded jobs so the caller can fail
    /// their linked audits. It does not re-check eligibility transactionally; a still-running
    /// attempt's guarded final write then finds the job no longer its own and rolls back.
    /// </summary>
    Task<IReadOnlyList<JobSummary>> DiscardStaleAsync(TimeSpan executingLongerThan, CancellationToken cancellationToken);
}

/// <summary>The error texts administrator recovery appends to a job's errors.</summary>
public static class JobRecoveryErrors
{
    /// <summary>
    /// The error <see cref="IJobRecovery.DiscardStaleAsync"/> appends to each job it discards,
    /// so a caller can recognize a stale discard after the fact.
    /// </summary>
    public const string Stale = "stale: executing past the administrator stale threshold";
}

public enum JobRecoveryOutcome
{
    /// <summary>The job changed.</summary>
    Succeeded,

    /// <summary>The job is in a state the action does not apply to; nothing changed.</summary>
    Ineligible,

    /// <summary>No job has the id, or its kind is not administrator-recoverable; nothing changed.</summary>
    NotFound
}

/// <summary>The outcome, and the job as it now is (<c>null</c> when not found).</summary>
public sealed record JobRecoveryResult(JobRecoveryOutcome Outcome, JobSummary? Job);
