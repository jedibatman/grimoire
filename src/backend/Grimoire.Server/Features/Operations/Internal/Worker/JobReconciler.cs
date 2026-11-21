using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Worker;

/// <summary>
/// The worker's hosted-timer reconciler (design Decision 6), run once at start and then every
/// minute. Each candidate is re-checked in its own transaction under its row lock, and any
/// trigger change is that transaction's last statement. Each phase pages through every
/// candidate in id order, so no row is skipped however many come before it.
/// <list type="bullet">
/// <item><b>Errored triggers.</b> A job trigger or recovery trigger that Quartz.NET left in its
/// <c>ERROR</c> state never fires. It is removed with a log event, so the next two rules
/// recover its job as they would after any lost trigger.</item>
/// <item><b>Lost trigger.</b> An <c>available</c>, <c>scheduled</c>, or <c>retryable</c> job with
/// no trigger, no fired entry, and no pending recovery trigger gets <c>job-{id}-{attempt+1}</c>
/// at its <c>scheduled_at</c>. A recovery trigger whose fired entry is on a checked-in instance
/// is pending, even on this instance before its runner has registered the fire.</item>
/// <item><b>Stuck attempt.</b> An <c>executing</c> job whose stored fire entry is not live, and
/// whose attempt no recovery trigger can still re-fire (one <c>WAITING</c>, <c>ACQUIRED</c>, or
/// <c>BLOCKED</c>; never one already executing or complete), for a full grace period records
/// <c>worker stopped during attempt N</c> and retries or discards. Liveness comes from the
/// database: the fired entry must exist in <c>qrtz_fired_triggers</c>, and its instance must be
/// checked in by Quartz.NET's own rule in <c>qrtz_scheduler_state</c>. This instance's own entry
/// must also be running here. The grace clock is in memory, so a restarted worker waits the
/// full period again.</item>
/// </list>
/// </summary>
internal sealed class JobReconciler(
    OperationsContexts contexts,
    OperationsScheduler scheduler,
    JobAttemptWriter writer,
    ActiveFires activeFires,
    ITargetReadinessGate gate,
    TimeProvider time,
    ILoggerFactory loggers) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan StuckGrace = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Slack past an instance's check-in interval before its fires count as dead: Quartz.NET's
    /// default cluster check-in misfire threshold.
    /// </summary>
    public static readonly TimeSpan CheckinSlack = TimeSpan.FromSeconds(7.5);

    /// <summary>The rows each phase reads per page.</summary>
    public const int PageSize = 100;

    private const string ErrorState = "ERROR";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);
    private readonly ConcurrentDictionary<(long JobId, string FireInstanceId), DateTimeOffset> _unseen = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.WhenOpenAsync(stoppingToken);
        await scheduler.WhenStartedAsync(stoppingToken);
        using var timer = new PeriodicTimer(Interval, time);
        do
        {
            try
            {
                await ReconcileAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (AggregateException)
            {
                // Each failed phase was logged where it failed; the next pass tries again.
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                TargetDiagnosticEvents.JobReconcilerFailed(_events, "scheduler");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// One reconciliation pass. A failed phase is logged and the later phases still run; the
    /// pass then throws an <see cref="AggregateException"/> of the phase failures.
    /// </summary>
    public async Task ReconcileAsync(CancellationToken cancellationToken)
    {
        var quartz = await scheduler.GetAsync(cancellationToken);
        List<Exception>? failures = null;
        await RunPhaseAsync("errored_triggers", () => RemoveErroredTriggersAsync(quartz, cancellationToken));
        await RunPhaseAsync("lost_triggers", () => RestoreLostTriggersAsync(quartz, cancellationToken));
        await RunPhaseAsync("stuck_attempts", () => RescueStuckAttemptsAsync(quartz, cancellationToken));
        if (failures is not null)
        {
            throw new AggregateException(failures);
        }

        async Task RunPhaseAsync(string phase, Func<Task> run)
        {
            try
            {
                await run();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                TargetDiagnosticEvents.JobReconcilerFailed(_events, phase);
                (failures ??= []).Add(exception);
            }
        }
    }

    private async Task RemoveErroredTriggersAsync(IScheduler quartz, CancellationToken cancellationToken)
    {
        var errored = new List<(TriggerKey Key, long? JobId, int Attempt, string Kind)>();
        await using (var context = await contexts.CreateAsync(cancellationToken))
        {
            var names = await context.Database
                .SqlQuery<string>($"""
                    SELECT trigger_name AS "Value"
                    FROM grimoire_operations.qrtz_triggers
                    WHERE sched_name = {OperationsQuartzConfiguration.SchedulerName}
                      AND trigger_group = {OperationsJobKeys.AttemptTriggerGroup}
                      AND trigger_state = {ErrorState}
                    ORDER BY trigger_name
                    """)
                .ToListAsync(cancellationToken);
            foreach (var name in names)
            {
                var parsed = OperationsJobKeys.TryParseAttempt(name, out var jobId, out var attempt);
                errored.Add((new TriggerKey(name, OperationsJobKeys.AttemptTriggerGroup), parsed ? jobId : null, attempt, "attempt"));
            }
        }

        foreach (var recovery in await RecoveryTriggersAsync(quartz, cancellationToken))
        {
            if (recovery.Errored)
            {
                errored.Add((recovery.Key, recovery.JobId, recovery.Attempt, "recovery"));
            }
        }

        foreach (var (key, jobId, attempt, kind) in errored)
        {
            if (await RemoveErroredTriggerAsync(quartz, key, jobId, cancellationToken))
            {
                TargetDiagnosticEvents.JobErroredTriggerRemoved(_events, jobId ?? 0, attempt, kind);
            }
        }
    }

    /// <summary>
    /// Removes one errored trigger. With a job id it locks the job row first and removes the
    /// trigger as the transaction's last statement, after re-checking it is still errored.
    /// </summary>
    private async Task<bool> RemoveErroredTriggerAsync(
        IScheduler quartz,
        TriggerKey key,
        long? jobId,
        CancellationToken cancellationToken)
    {
        if (jobId is not { } id)
        {
            return await quartz.GetTriggerState(key, cancellationToken) == TriggerState.Error
                && await quartz.UnscheduleJob(key, cancellationToken);
        }

        await using var context = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await JobRows.LockAsync(context, id, cancellationToken);
        if (!await IsErroredAsync(transaction.GetDbTransaction(), key, cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        var enlistment = await scheduler.UnscheduleEnlistedAsync(transaction.GetDbTransaction(), key, cancellationToken);
        using (enlistment)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    private async Task RestoreLostTriggersAsync(IScheduler quartz, CancellationToken cancellationToken)
    {
        HashSet<long>? recovering = null;
        for (long after = 0; ;)
        {
            List<long> candidates;
            await using (var context = await contexts.CreateAsync(cancellationToken))
            {
                candidates = await context.Database
                    .SqlQuery<long>($"""
                        SELECT j.id AS "Value"
                        FROM grimoire_operations.jobs j
                        WHERE j.state IN ('available', 'scheduled', 'retryable')
                          AND j.id > {after}
                          AND NOT EXISTS (
                              SELECT 1 FROM grimoire_operations.qrtz_triggers t
                              WHERE t.sched_name = {OperationsQuartzConfiguration.SchedulerName}
                                AND t.trigger_group = {OperationsJobKeys.AttemptTriggerGroup}
                                AND t.trigger_name LIKE 'job-' || j.id || '-%'
                                AND t.trigger_state <> {ErrorState})
                          AND NOT EXISTS (
                              SELECT 1 FROM grimoire_operations.qrtz_fired_triggers f
                              WHERE f.sched_name = {OperationsQuartzConfiguration.SchedulerName}
                                AND f.trigger_group = {OperationsJobKeys.AttemptTriggerGroup}
                                AND f.trigger_name LIKE 'job-' || j.id || '-%')
                        ORDER BY j.id
                        LIMIT {PageSize}
                        """)
                    .ToListAsync(cancellationToken);
            }

            if (candidates.Count == 0)
            {
                return;
            }

            recovering ??= await PendingRecoveryJobIdsAsync(quartz, cancellationToken);
            foreach (var jobId in candidates.Where(id => !recovering.Contains(id)))
            {
                await RestoreLostTriggerAsync(quartz, jobId, cancellationToken);
            }

            if (candidates.Count < PageSize)
            {
                return;
            }

            after = candidates[^1];
        }
    }

    private async Task RestoreLostTriggerAsync(IScheduler quartz, long jobId, CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var row = await JobRows.LockAsync(context, jobId, cancellationToken);
        if (row is null
            || row.State is not (JobStates.Available or JobStates.Scheduled or JobStates.Retryable)
            || await AttemptTriggersAsync(transaction.GetDbTransaction(), jobId, cancellationToken) > 0
            || (await PendingRecoveryJobIdsAsync(quartz, cancellationToken)).Contains(jobId))
        {
            await transaction.RollbackAsync(cancellationToken);
            return;
        }

        var enlistment = await scheduler.ScheduleEnlistedAsync(
            transaction.GetDbTransaction(),
            OperationsJobKeys.AttemptTrigger(time, row.Queue, row.Id, row.Attempt + 1, row.ScheduledAt),
            TriggerConflict.Replace,
            cancellationToken);
        using (enlistment)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        TargetDiagnosticEvents.JobTriggerReconciled(_events, row.Id, row.Kind, row.Queue, row.Attempt + 1);
    }

    private async Task RescueStuckAttemptsAsync(IScheduler quartz, CancellationToken cancellationToken)
    {
        var observed = new HashSet<(long, string)>();
        HashSet<(long, int)>? recovering = null;
        for (long after = 0; ;)
        {
            List<OperationsJob> executing;
            await using (var context = await contexts.CreateAsync(cancellationToken))
            {
                executing = await context.Jobs
                    .AsNoTracking()
                    .Where(job => job.State == JobStates.Executing && job.Id > after)
                    .OrderBy(job => job.Id)
                    .Take(PageSize)
                    .ToListAsync(cancellationToken);
            }

            if (executing.Count == 0)
            {
                break;
            }

            recovering ??= PendingRecoveryAttempts(await RecoveryTriggersAsync(quartz, cancellationToken));
            var live = await LiveFiresAsync(
                quartz,
                [.. executing.Select(static job => job.FireInstanceId).OfType<string>()],
                cancellationToken);
            var now = time.GetUtcNow();
            foreach (var job in executing)
            {
                var key = (job.Id, job.FireInstanceId ?? string.Empty);
                observed.Add(key);
                if ((job.FireInstanceId is { } fire && live.Contains(fire)) || recovering.Contains((job.Id, job.Attempt)))
                {
                    _unseen.TryRemove(key, out _);
                    continue;
                }

                var since = _unseen.GetOrAdd(key, now);
                if (now - since >= StuckGrace)
                {
                    await RescueAsync(quartz, job.Id, job.Attempt, job.FireInstanceId, cancellationToken);
                    _unseen.TryRemove(key, out _);
                }
            }

            if (executing.Count < PageSize)
            {
                break;
            }

            after = executing[^1].Id;
        }

        foreach (var stale in _unseen.Keys.Where(key => !observed.Contains(key)))
        {
            _unseen.TryRemove(stale, out _);
        }
    }

    private async Task RescueAsync(
        IScheduler quartz,
        long jobId,
        int attempt,
        string? fireInstanceId,
        CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var row = await JobRows.LockAsync(context, jobId, cancellationToken);
        if (row is not { State: JobStates.Executing }
            || row.Attempt != attempt
            || !string.Equals(row.FireInstanceId, fireInstanceId, StringComparison.Ordinal)
            || (fireInstanceId is not null && (await LiveFiresAsync(quartz, [fireInstanceId], cancellationToken)).Count > 0))
        {
            await transaction.RollbackAsync(cancellationToken);
            return;
        }

        var (outcome, enlistment) = await writer.FailAsync(
            context,
            transaction.GetDbTransaction(),
            jobId,
            attempt,
            JobRows.StoppedAttempt(attempt),
            cancellationToken);
        using (enlistment)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        if (outcome != FailureOutcome.Lost)
        {
            TargetDiagnosticEvents.JobStoppedAttemptRecorded(_events, row.Id, row.Kind, row.Queue, attempt, "reconciler");
            TargetDiagnosticEvents.JobAttemptFailed(
                _events, row.Id, row.Kind, row.Queue, attempt, "stopped", outcome == FailureOutcome.Discarded, 0);
        }
    }

    /// <summary>
    /// The fire instance ids among <paramref name="fireInstanceIds"/> that are still live: held by
    /// a checked-in instance (<see cref="CheckedInFiresAsync"/>), and, for this instance's own
    /// entry, with its fire also running here.
    /// </summary>
    private async Task<HashSet<string>> LiveFiresAsync(
        IScheduler quartz,
        string[] fireInstanceIds,
        CancellationToken cancellationToken)
    {
        var own = quartz.SchedulerInstanceId;
        return [.. (await CheckedInFiresAsync(quartz, fireInstanceIds, cancellationToken))
            .Where(holder => !string.Equals(holder.InstanceName, own, StringComparison.Ordinal) || activeFires.Contains(holder.EntryId))
            .Select(static holder => holder.EntryId)];
    }

    /// <summary>
    /// The fired entries among <paramref name="fireInstanceIds"/> that exist and whose scheduler
    /// instance is checked in by Quartz.NET's own cluster rule: its last check-in plus the larger
    /// of its check-in interval and the time since this instance's own last check-in, plus
    /// <see cref="CheckinSlack"/>, is not yet past. The second term keeps a slow observer from
    /// declaring others dead. This instance's own entries count whether or not their fire is
    /// running here yet.
    /// </summary>
    private async Task<List<FireHolder>> CheckedInFiresAsync(
        IScheduler quartz,
        string[] fireInstanceIds,
        CancellationToken cancellationToken)
    {
        if (fireInstanceIds.Length == 0)
        {
            return [];
        }

        var own = quartz.SchedulerInstanceId;
        var now = time.GetUtcNow().UtcTicks;
        await using var context = await contexts.CreateAsync(cancellationToken);
        return await context.Database
            .SqlQuery<FireHolder>($"""
                SELECT f.entry_id AS "EntryId", f.instance_name AS "InstanceName"
                FROM grimoire_operations.qrtz_fired_triggers f
                JOIN grimoire_operations.qrtz_scheduler_state s
                  ON s.sched_name = f.sched_name AND s.instance_name = f.instance_name
                WHERE f.sched_name = {OperationsQuartzConfiguration.SchedulerName}
                  AND f.entry_id = ANY({fireInstanceIds})
                  AND s.last_checkin_time
                      + GREATEST(
                          s.checkin_interval * {TimeSpan.TicksPerMillisecond},
                          {now} - COALESCE(
                              (SELECT o.last_checkin_time FROM grimoire_operations.qrtz_scheduler_state o
                               WHERE o.sched_name = f.sched_name AND o.instance_name = {own}),
                              {now}))
                      + {CheckinSlack.Ticks} >= {now}
                """)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Every cluster-recovery trigger, with the job and attempt it carries and its raw
    /// <c>qrtz_triggers.trigger_state</c>. The raw state is read from the store because
    /// Quartz.NET's <see cref="TriggerState"/> folds a trigger whose last run is executing into
    /// the same value as one still waiting to fire.
    /// </summary>
    private async Task<List<RecoveryTrigger>> RecoveryTriggersAsync(IScheduler quartz, CancellationToken cancellationToken)
    {
        List<StoredTrigger> stored;
        await using (var context = await contexts.CreateAsync(cancellationToken))
        {
            stored = await context.Database
                .SqlQuery<StoredTrigger>($"""
                    SELECT t.trigger_name AS "Name", t.trigger_state AS "State",
                           (SELECT min(f.entry_id) FROM grimoire_operations.qrtz_fired_triggers f
                            WHERE f.sched_name = t.sched_name AND f.trigger_group = t.trigger_group
                              AND f.trigger_name = t.trigger_name) AS "FiredEntryId"
                    FROM grimoire_operations.qrtz_triggers t
                    WHERE t.sched_name = {OperationsQuartzConfiguration.SchedulerName}
                      AND t.trigger_group = {SchedulerConstants.DefaultRecoveryGroup}
                    ORDER BY t.trigger_name
                    """)
                .ToListAsync(cancellationToken);
        }

        var triggers = new List<RecoveryTrigger>();
        foreach (var row in stored)
        {
            var key = new TriggerKey(row.Name, SchedulerConstants.DefaultRecoveryGroup);
            var trigger = await quartz.GetTrigger(key, cancellationToken);
            if (trigger is null)
            {
                continue;
            }

            var data = trigger.JobDataMap;
            long? jobId = data.ContainsKey(OperationsJobKeys.JobIdKey) ? data.GetLong(OperationsJobKeys.JobIdKey) : null;
            var attempt = data.ContainsKey(OperationsJobKeys.AttemptKey) ? data.GetInt(OperationsJobKeys.AttemptKey) : 0;
            triggers.Add(new RecoveryTrigger(key, jobId, attempt, row.State, row.FiredEntryId));
        }

        return triggers;
    }

    /// <summary>
    /// The jobs a recovery trigger still holds: one that can still fire (<c>WAITING</c>,
    /// <c>ACQUIRED</c>, or <c>BLOCKED</c>), or one whose fire is in progress, with a fired entry
    /// on a checked-in instance, and has not claimed the row yet. This instance's own entry counts
    /// without its fire running here yet, which closes the gap between Quartz.NET writing a
    /// recovering fire's entry and the runner registering the fire, just as any fired entry keeps
    /// an attempt trigger's job out of the lost-trigger pass. A trigger stored as
    /// <c>EXECUTING</c> or <c>COMPLETE</c> whose fired entry is gone or on a lapsed instance
    /// holds nothing.
    /// </summary>
    private async Task<HashSet<long>> PendingRecoveryJobIdsAsync(IScheduler quartz, CancellationToken cancellationToken)
    {
        var triggers = await RecoveryTriggersAsync(quartz, cancellationToken);
        var held = (await CheckedInFiresAsync(
                quartz,
                [.. triggers.Select(static trigger => trigger.FiredEntryId).OfType<string>()],
                cancellationToken))
            .Select(static holder => holder.EntryId)
            .ToHashSet(StringComparer.Ordinal);
        return [.. triggers
            .Where(trigger => trigger.JobId is not null
                && !trigger.Errored
                && (trigger.CanStillFire || (trigger.FiredEntryId is { } entry && held.Contains(entry))))
            .Select(static trigger => trigger.JobId!.Value)];
    }

    /// <summary>
    /// The attempts a recovery trigger will still re-fire. Only a trigger that can still fire
    /// counts (<c>WAITING</c>, <c>ACQUIRED</c>, or <c>BLOCKED</c>). A trigger whose run is in
    /// progress or done (<c>EXECUTING</c>, <c>COMPLETE</c>) stays stored until that run ends or
    /// cluster recovery removes it; an attempt it claimed is judged by fired-entry liveness alone.
    /// </summary>

    private static HashSet<(long, int)> PendingRecoveryAttempts(List<RecoveryTrigger> triggers) =>
        [.. triggers.Where(static trigger => trigger.CanStillFire && trigger.JobId is not null).Select(static trigger => (trigger.JobId!.Value, trigger.Attempt))];

    private static async Task<bool> IsErroredAsync(DbTransaction transaction, TriggerKey key, CancellationToken cancellationToken)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT count(*) FROM grimoire_operations.qrtz_triggers
            WHERE sched_name = @sched AND trigger_group = @group AND trigger_name = @name AND trigger_state = @state
            """;
        AddParameter(command, "sched", OperationsQuartzConfiguration.SchedulerName);
        AddParameter(command, "group", key.Group);
        AddParameter(command, "name", key.Name);
        AddParameter(command, "state", ErrorState);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))! > 0;
    }

    /// <summary>The job's attempt triggers that can still fire, and its fired entries.</summary>
    private static async Task<long> AttemptTriggersAsync(
        DbTransaction transaction,
        long jobId,
        CancellationToken cancellationToken)
    {
        await using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT
                (SELECT count(*) FROM grimoire_operations.qrtz_triggers
                 WHERE sched_name = @sched AND trigger_group = @group AND trigger_name LIKE @pattern
                   AND trigger_state <> @error)
              + (SELECT count(*) FROM grimoire_operations.qrtz_fired_triggers
                 WHERE sched_name = @sched AND trigger_group = @group AND trigger_name LIKE @pattern)
            """;
        AddParameter(command, "sched", OperationsQuartzConfiguration.SchedulerName);
        AddParameter(command, "group", OperationsJobKeys.AttemptTriggerGroup);
        AddParameter(command, "pattern", OperationsJobKeys.AttemptPattern(jobId));
        AddParameter(command, "error", ErrorState);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }

    private sealed record RecoveryTrigger(TriggerKey Key, long? JobId, int Attempt, string State, string? FiredEntryId)
    {
        /// <summary>The Quartz.NET ADO.NET store states from which a trigger can still fire.</summary>
        private static readonly string[] FiringStates = ["WAITING", "ACQUIRED", "BLOCKED"];

        public bool Errored => State == ErrorState;

        public bool CanStillFire => FiringStates.Contains(State, StringComparer.Ordinal);
    }

    /// <summary>A stored trigger's name and raw state.</summary>
    private sealed class StoredTrigger
    {
        public string Name { get; init; } = string.Empty;

        public string State { get; init; } = string.Empty;

        public string? FiredEntryId { get; init; }
    }

    /// <summary>A fired entry and the scheduler instance that holds it.</summary>
    private sealed class FireHolder
    {
        public string EntryId { get; init; } = string.Empty;

        public string InstanceName { get; init; } = string.Empty;
    }
}
