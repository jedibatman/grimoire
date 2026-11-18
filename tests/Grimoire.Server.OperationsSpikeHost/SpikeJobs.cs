using Npgsql;
using Quartz;

namespace Grimoire.Server.OperationsSpikeHost;

/// <summary>Records each execution and returns: the spike's Roles, Lock-hold, and Cron checks count these.</summary>
public sealed class SpikeCountingJob(SpikeProbe probe) : IJob
{
    public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        probe.Record(SpikeEvents.From(context, "executed"));
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// The spike's test-only stand-in for the per-queue runner of design Decisions 5 and 6:
/// one fire claims a <c>grimoire_operations.jobs</c> row for the attempt its trigger
/// names, then holds it until released, timed out, or cancelled. It shows the three
/// outcomes the Recovery check tells apart:
/// <list type="bullet">
/// <item>the scheduler's shutdown cancellation: write nothing and rethrow, so Quartz
/// hands the firing back for recovery;</item>
/// <item>the runner's own attempt timeout (<c>CancelAfter</c>): an ordinary attempt
/// failure, recorded in <c>errors</c>;</item>
/// <item>a recovering fire that finds the row still <c>executing</c> at the expected
/// attempt: <c>worker stopped during attempt N</c>.</item>
/// </list>
/// </summary>
[DisallowConcurrentExecution]
public sealed class SpikeQueuedJobRunner(SpikeProbe probe, SpikeRunnerSettings settings) : IJob
{
    public const string JobIdKey = "job_id";
    public const string AttemptKey = "attempt";
    public const string TimeoutMillisecondsKey = "timeout_ms";
    public const string HoldMillisecondsKey = "hold_ms";

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var data = context.MergedJobDataMap;
        var jobId = data.GetLong(JobIdKey);
        var attempt = data.GetInt(AttemptKey);
        var timeout = TimeSpan.FromMilliseconds(data.GetInt(TimeoutMillisecondsKey));
        var hold = data.ContainsKey(HoldMillisecondsKey)
            ? TimeSpan.FromMilliseconds(data.GetInt(HoldMillisecondsKey))
            : Timeout.InfiniteTimeSpan;

        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        await connection.OpenAsync(CancellationToken.None);

        if (context.Recovering)
        {
            // The attempt this fire's trigger named was interrupted by a stop. Record it
            // once, guarded on the row still being that attempt's.
            var recorded = await ExecuteAsync(
                connection,
                """
                UPDATE grimoire_operations.jobs
                SET state = 'retryable',
                    errors = errors || jsonb_build_array(jsonb_build_object(
                        'attempt', attempt,
                        'at', now(),
                        'error', 'worker stopped during attempt ' || attempt)),
                    fire_instance_id = NULL
                WHERE id = @id AND state = 'executing' AND attempt = @attempt
                """,
                jobId,
                attempt,
                context);
            probe.Record(SpikeEvents.From(context, recorded == 1 ? "recovered_stopped_attempt" : "recovered_nothing"));
            return;
        }

        var claimed = await ExecuteAsync(
            connection,
            """
            UPDATE grimoire_operations.jobs
            SET state = 'executing',
                attempt = attempt + 1,
                attempted_at = now(),
                attempted_by = @instance,
                fire_instance_id = @fire
            WHERE id = @id
              AND state IN ('available', 'scheduled', 'retryable')
              AND attempt = @attempt - 1
            """,
            jobId,
            attempt,
            context);
        if (claimed == 0)
        {
            probe.Record(SpikeEvents.From(context, "duplicate"));
            return;
        }

        probe.Record(SpikeEvents.From(context, "claimed"));

        using var attemptTimeout = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, attemptTimeout.Token);
        try
        {
            await Task.Delay(hold, linked.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The scheduler's shutdown (or an interrupt): no write at all.
            probe.Record(SpikeEvents.From(context, "shutdown_rethrown"));
            throw;
        }
        catch (OperationCanceledException) when (attemptTimeout.IsCancellationRequested)
        {
            var failed = await ExecuteAsync(
                connection,
                """
                UPDATE grimoire_operations.jobs
                SET state = 'retryable',
                    errors = errors || jsonb_build_array(jsonb_build_object(
                        'attempt', attempt,
                        'at', now(),
                        'error', 'attempt timed out')),
                    fire_instance_id = NULL
                WHERE id = @id AND state = 'executing' AND attempt = @attempt
                """,
                jobId,
                attempt,
                context);
            probe.Record(SpikeEvents.From(context, failed == 1 ? "timed_out" : "timed_out_unrecorded"));
            return;
        }

        await ExecuteAsync(
            connection,
            """
            UPDATE grimoire_operations.jobs
            SET state = 'completed', completed_at = now()
            WHERE id = @id AND state = 'executing' AND attempt = @attempt
            """,
            jobId,
            attempt,
            context);
        probe.Record(SpikeEvents.From(context, "completed"));
    }

    private static async Task<int> ExecuteAsync(
        NpgsqlConnection connection,
        string sql,
        long jobId,
        int attempt,
        IJobExecutionContext context)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", jobId);
        command.Parameters.AddWithValue("attempt", attempt);
        command.Parameters.AddWithValue("instance", context.Scheduler.SchedulerInstanceId);
        command.Parameters.AddWithValue("fire", context.FireInstanceId);

        // Never the job's cancellation token: a shutdown must not tear a write in half.
        return await command.ExecuteNonQueryAsync(CancellationToken.None);
    }
}

internal static class SpikeEvents
{
    public static SpikeEvent From(IJobExecutionContext context, string kind)
    {
        return new SpikeEvent(
            kind,
            context.Trigger.Key.Name,
            context.Scheduler.SchedulerInstanceId,
            context.Recovering,
            context.ScheduledFireTimeUtc,
            context.FireTimeUtc,
            DateTimeOffset.UtcNow,
            context.FireInstanceId,
            context.Recovering ? context.RecoveringTriggerKey?.Name : null);
    }
}
