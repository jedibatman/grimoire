namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>What <see cref="IJobScheduleRunner.RunAsync"/> observed.</summary>
public enum JobScheduleRunOutcome
{
    /// <summary>The fire queued a new job.</summary>
    Queued,

    /// <summary>The fire reused the incomplete job already holding the schedule's partition.</summary>
    Reused,

    /// <summary>No declared schedule has the name, or a worker has not registered its trigger yet; nothing was fired.</summary>
    UnknownSchedule,

    /// <summary>No worker ran the fire within the wait, so it was withdrawn and nothing was queued.</summary>
    NoWorker,

    /// <summary>A worker ran the fire, but it queued no job and no incomplete job held the partition, so the enqueue failed.</summary>
    NoJob
}

/// <summary>The outcome of one on-demand schedule fire and, when known, the job it queued or reused.</summary>
public sealed record JobScheduleRun(JobScheduleRunOutcome Outcome, JobSummary? Job);

/// <summary>
/// Fires one registered schedule now (design Decision 12, <c>jobs run-schedule</c>): Quartz's own
/// <c>TriggerJob</c> on the schedule enqueue job with a copy of the schedule's stored job data, so
/// a worker queues the job through the same <c>ScheduledEnqueueJob</c> code and partition rules
/// as a cron fire. The schedule's cron trigger is never changed, so its next fire time stays.
/// </summary>
public interface IJobScheduleRunner
{
    /// <summary>
    /// Stores the manual fire, then waits up to <paramref name="wait"/> for a worker to run it
    /// and reports the queued or reused job; a fire no worker ran in time is withdrawn.
    /// </summary>
    Task<JobScheduleRun> RunAsync(string name, TimeSpan wait, CancellationToken cancellationToken);
}
