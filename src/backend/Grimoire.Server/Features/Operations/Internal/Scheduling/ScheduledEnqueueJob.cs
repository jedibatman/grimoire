using System.Data;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// The separate enqueue job the cron triggers fire (design Decision 6). It enqueues the
/// schedule's kind through the ordinary partition rules on its own <c>READ COMMITTED</c>
/// transaction, so a fire while an incomplete job holds the partition reuses that job.
/// </summary>
internal sealed class ScheduledEnqueueJob(OperationsContexts contexts, JobEnqueuer enqueuer) : IJob
{
    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var data = context.MergedJobDataMap;
        var kind = data.GetString(OperationsJobKeys.ScheduleKindKey)
            ?? throw new InvalidOperationException("A schedule trigger names no job kind.");
        var args = data.GetString(OperationsJobKeys.ScheduleArgsKey) ?? "{}";
        var uniqueKey = OperationsJobKeys.ScheduleUniqueKey(data);

        await using var operations = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await operations.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);
        using var result = await enqueuer.EnqueueJsonAsync(
            transaction.GetDbTransaction(),
            kind,
            args,
            uniqueKey,
            scheduledAt: null,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}

/// <summary>
/// Registers the declared schedules at worker start (design Decision 6): each is a UTC cron
/// trigger <c>schedule-{name}</c> with the <c>DoNothing</c> misfire instruction, written only
/// when missing or changed, and a schedule trigger no feature declares any more is removed.
/// </summary>
internal sealed class ScheduleRegistrar(IEnumerable<JobSchedule> schedules, JobKindCatalog kinds, TimeProvider time)
{
    public async Task<int> RegisterAsync(IScheduler scheduler, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scheduler);

        var declared = schedules.ToList();
        var names = new HashSet<TriggerKey>();
        foreach (var schedule in declared)
        {
            kinds.Require(schedule.Kind);
            var key = OperationsJobKeys.Schedule(schedule.Name);
            if (!names.Add(key))
            {
                throw new InvalidOperationException($"The schedule {schedule.Name} is declared more than once.");
            }

            var existing = await scheduler.GetTrigger(key, cancellationToken);
            if (existing is ICronTrigger cron
                && cron.CronExpressionString == schedule.CronExpression
                && cron.TimeZone.Id == TimeZoneInfo.Utc.Id
                && cron.MisfireInstruction == CronTriggerMisfireInstruction.DoNothing
                && cron.JobKey.Equals(OperationsJobKeys.EnqueueJob)
                && cron.JobDataMap.GetString(OperationsJobKeys.ScheduleKindKey) == schedule.Kind
                && cron.JobDataMap.GetString(OperationsJobKeys.ScheduleArgsKey) == schedule.ArgsJson
                && OperationsJobKeys.ScheduleUniqueKey(cron.JobDataMap) == schedule.UniqueKey
                // Quartz leaves a trigger in ERROR until it is replaced; a matching one is
                // stored again so a restart repairs it.
                && await scheduler.GetTriggerState(key, cancellationToken) != TriggerState.Error)
            {
                continue;
            }

            var builder = TriggerBuilder.Create(time)
                .WithIdentity(key)
                .ForJob(OperationsJobKeys.EnqueueJob)
                .WithSchedule(CronScheduleBuilder.Create(schedule.CronExpression)
                    .InTimeZone(TimeZoneInfo.Utc)
                    .WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))
                .UsingJobData(OperationsJobKeys.ScheduleKindKey, schedule.Kind)
                .UsingJobData(OperationsJobKeys.ScheduleArgsKey, schedule.ArgsJson);
            // A null key (never conflicts) is left out, so the empty string stays a real
            // partition key, as remote pricing's is.
            if (schedule.UniqueKey is not null)
            {
                builder = builder.UsingJobData(OperationsJobKeys.ScheduleUniqueKeyKey, schedule.UniqueKey);
            }

            var trigger = builder.Build();
            await scheduler.ScheduleTrigger(trigger, TriggerConflict.Replace, cancellationToken);
        }

        var registered = await OperationsJobKeys.TriggerKeysAsync(scheduler, OperationsJobKeys.ScheduleTriggerGroup, cancellationToken);
        foreach (var key in registered.Where(key => !names.Contains(key)))
        {
            await scheduler.UnscheduleJob(key, cancellationToken);
        }

        return declared.Count;
    }
}
