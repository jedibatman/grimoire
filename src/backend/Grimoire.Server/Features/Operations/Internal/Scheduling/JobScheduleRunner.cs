using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// <see cref="IJobScheduleRunner"/> on the clustered store, through Quartz's own
/// <see cref="IScheduler.TriggerJob(JobKey, JobDataMap, CancellationToken)"/> on the schedule
/// enqueue job. The data is the cron trigger's own map, copied whole, so the unique key reaches
/// <c>ScheduledEnqueueJob</c> exactly as a cron fire carries it. Storing the manual fire needs
/// no started scheduler, as web's attempt triggers do not; a worker fires it and Quartz then
/// deletes it. The manual fire lands in Quartz's default group, which neither
/// <c>JobReconciler</c> (<c>jobs</c> and recovery) nor <c>ScheduleRegistrar</c>
/// (<c>schedules</c>) touches. Nothing here writes a <c>qrtz_*</c> table directly.
/// </summary>
internal sealed class JobScheduleRunner(
    IEnumerable<JobSchedule> schedules,
    OperationsScheduler scheduler,
    OperationsContexts contexts,
    JobKindCatalog kinds,
    TimeProvider time) : IJobScheduleRunner
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private static readonly string[] IncompleteStates =
        [JobStates.Available, JobStates.Scheduled, JobStates.Executing, JobStates.Retryable];

    public async Task<JobScheduleRun> RunAsync(string name, TimeSpan wait, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (!schedules.Any(schedule => string.Equals(schedule.Name, name, StringComparison.Ordinal)))
        {
            return new JobScheduleRun(JobScheduleRunOutcome.UnknownSchedule, null);
        }

        var quartz = await scheduler.GetAsync(cancellationToken);
        if (await quartz.GetTrigger(OperationsJobKeys.Schedule(name), cancellationToken) is not ICronTrigger cron ||
            cron.JobDataMap.GetString(OperationsJobKeys.ScheduleKindKey) is not { } kind ||
            kinds.Find(kind) is not { } entry)
        {
            return new JobScheduleRun(JobScheduleRunOutcome.UnknownSchedule, null);
        }

        var data = new JobDataMap();
        foreach (var (key, value) in cron.JobDataMap)
        {
            data[key] = value;
        }

        var queue = entry.Kind.Queue;
        var uniqueKey = OperationsJobKeys.ScheduleUniqueKey(data);
        long watermark;
        long? holderId;
        await using (var context = await contexts.CreateAsync(cancellationToken))
        {
            watermark = await context.Jobs.Where(job => job.Queue == queue).MaxAsync(job => (long?)job.Id, cancellationToken) ?? 0;

            // The incomplete job holding the partition before the fire is the one a reuse finds.
            holderId = uniqueKey is null
                ? null
                : await context.Jobs.AsNoTracking()
                    .Where(job => job.Queue == queue && job.UniqueKey == uniqueKey && IncompleteStates.Contains(job.State))
                    .OrderByDescending(job => job.Id)
                    .Select(job => (long?)job.Id)
                    .FirstOrDefaultAsync(cancellationToken);
        }

        var before = await ManualFireKeysAsync(quartz, cancellationToken);
        await quartz.TriggerJob(OperationsJobKeys.EnqueueJob, data, cancellationToken);

        // Quartz names the manual fire itself; it is the enqueue job's one new non-schedule
        // trigger. None at all means a worker already ran and deleted it.
        var fired = (await ManualFireKeysAsync(quartz, cancellationToken)).Except(before).ToList();
        var deadline = time.GetUtcNow() + wait;
        while (await StoredAsync(quartz, fired, cancellationToken) is { Count: > 0 } stored)
        {
            foreach (var key in stored)
            {
                if (await quartz.GetTriggerState(key, cancellationToken) == TriggerState.Error)
                {
                    // No reconciler phase watches the default group, so an errored fire is removed here.
                    await WithdrawAsync(quartz, stored, cancellationToken);
                    throw new InvalidOperationException($"The fire of schedule {name} failed in the scheduler.");
                }
            }

            if (time.GetUtcNow() >= deadline)
            {
                // A fire a worker is running reads COMPLETE until its run ends: wait for it, up
                // to one more wait, instead of misreporting an enqueue that commits.
                var running = false;
                foreach (var key in stored)
                {
                    running |= await quartz.GetTriggerState(key, cancellationToken) == TriggerState.Complete;
                }

                if (running && time.GetUtcNow() < deadline + wait)
                {
                    await Task.Delay(PollInterval, time, cancellationToken);
                    continue;
                }

                // Withdraw the fire so a later worker start does not run a stale request.
                if (await WithdrawAsync(quartz, stored, cancellationToken))
                {
                    return new JobScheduleRun(JobScheduleRunOutcome.NoWorker, null);
                }

                break;
            }

            await Task.Delay(PollInterval, time, cancellationToken);
        }

        await using var read = await contexts.CreateAsync(cancellationToken);
        var queued = await read.Jobs.AsNoTracking()
            .Where(job => job.Queue == queue && job.Kind == kind && job.Id > watermark)
            .Where(job => uniqueKey == null || job.UniqueKey == uniqueKey)
            .OrderBy(job => job.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (queued is not null)
        {
            return new JobScheduleRun(JobScheduleRunOutcome.Queued, JobRows.ToSummary(queued));
        }

        var reused = holderId is null
            ? null
            : await read.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == holderId, cancellationToken);
        return reused is null
            ? new JobScheduleRun(JobScheduleRunOutcome.NoJob, null)
            : new JobScheduleRun(JobScheduleRunOutcome.Reused, JobRows.ToSummary(reused));
    }

    private static async Task<HashSet<TriggerKey>> ManualFireKeysAsync(IScheduler quartz, CancellationToken cancellationToken) =>
        (await quartz.GetTriggersOfJob(OperationsJobKeys.EnqueueJob, cancellationToken))
            .Select(static trigger => trigger.Key)
            .Where(static key => !string.Equals(key.Group, OperationsJobKeys.ScheduleTriggerGroup, StringComparison.Ordinal))
            .ToHashSet();

    /// <summary>Unschedules the fires; true when any was still stored and is now removed.</summary>
    private static async Task<bool> WithdrawAsync(IScheduler quartz, List<TriggerKey> keys, CancellationToken cancellationToken)
    {
        var withdrawn = false;
        foreach (var key in keys)
        {
            withdrawn |= await quartz.UnscheduleJob(key, cancellationToken);
        }

        return withdrawn;
    }

    private static async Task<List<TriggerKey>> StoredAsync(IScheduler quartz, List<TriggerKey> keys, CancellationToken cancellationToken)
    {
        var stored = new List<TriggerKey>(keys.Count);
        foreach (var key in keys)
        {
            if (await quartz.GetTrigger(key, cancellationToken) is not null)
            {
                stored.Add(key);
            }
        }

        return stored;
    }
}
