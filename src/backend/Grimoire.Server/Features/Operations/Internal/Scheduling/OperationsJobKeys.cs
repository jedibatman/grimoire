using System.Globalization;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// The Quartz.NET layout of design Decision 5: one durable runner job per queue in group
/// <c>queues</c>; one simple trigger per attempt, <c>job-{id}-{attempt}</c> in group
/// <c>jobs</c>, carrying the job id and the attempt it expects; and the separate enqueue
/// job that the cron triggers (<c>schedule-{name}</c> in group <c>schedules</c>) fire.
/// </summary>
internal static class OperationsJobKeys
{
    public const string QueueJobGroup = "queues";
    public const string AttemptTriggerGroup = "jobs";
    public const string ScheduleTriggerGroup = "schedules";
    public const string EnqueueJobGroup = "operations";
    public const string EnqueueJobName = "schedule-enqueue";

    public const string JobIdKey = "job_id";
    public const string AttemptKey = "attempt";

    public const string ScheduleKindKey = "kind";
    public const string ScheduleArgsKey = "args";
    public const string ScheduleUniqueKeyKey = "unique_key";

    /// <summary>
    /// A schedule trigger's stored unique key: absent means null (never conflicts), and the
    /// empty string is a real key.
    /// </summary>
    public static string? ScheduleUniqueKey(JobDataMap data) =>
        data.TryGetValue(ScheduleUniqueKeyKey, out var value) ? value as string : null;

    public static JobKey EnqueueJob { get; } = new(EnqueueJobName, EnqueueJobGroup);

    public static JobKey Queue(string queue) => new(queue, QueueJobGroup);

    public static TriggerKey Attempt(long jobId, int attempt) =>
        new(string.Create(CultureInfo.InvariantCulture, $"job-{jobId}-{attempt}"), AttemptTriggerGroup);

    /// <summary>Reads the job id and attempt back from an attempt trigger name, <c>job-{id}-{attempt}</c>.</summary>
    public static bool TryParseAttempt(string triggerName, out long jobId, out int attempt)
    {
        ArgumentNullException.ThrowIfNull(triggerName);
        jobId = 0;
        attempt = 0;
        var parts = triggerName.Split('-');
        return parts.Length == 3
            && parts[0] == "job"
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out jobId)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out attempt);
    }

    /// <summary>The SQL <c>LIKE</c> pattern matching every attempt trigger of a job.</summary>
    public static string AttemptPattern(long jobId) =>
        string.Create(CultureInfo.InvariantCulture, $"job-{jobId}-%");

    public static TriggerKey Schedule(string name) => new($"schedule-{name}", ScheduleTriggerGroup);

    /// <summary>Every trigger key in <paramref name="group"/>.</summary>
    public static async Task<List<TriggerKey>> TriggerKeysAsync(
        IScheduler scheduler,
        string group,
        CancellationToken cancellationToken)
    {
        var page = await scheduler.QueryTriggers(
            new TriggerQuery { Group = GroupMatcher<TriggerKey>.GroupEquals(group), Take = PagedQuery.All },
            cancellationToken);
        return [.. page.Items.Select(static header => header.Key)];
    }

    /// <summary>
    /// The trigger for attempt <paramref name="attempt"/> of a job: due at
    /// <paramref name="startAt"/> and fired at once when late (<c>FireNow</c>).
    /// </summary>
    public static ITrigger AttemptTrigger(
        TimeProvider time,
        string queue,
        long jobId,
        int attempt,
        DateTimeOffset startAt)
    {
        return TriggerBuilder.Create(time)
            .WithIdentity(Attempt(jobId, attempt))
            .ForJob(Queue(queue))
            .StartAt(startAt)
            .WithSchedule(SimpleScheduleBuilder.Create()
                .WithMisfireInstruction(SimpleTriggerMisfireInstruction.FireNow))
            .UsingJobData(JobIdKey, jobId)
            .UsingJobData(AttemptKey, attempt)
            .Build();
    }
}
