using System.Globalization;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Quartz;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// The durable per-queue runner of design Decisions 5 and 6. One fire runs one attempt: the
/// trigger names the job and the attempt it expects.
/// <list type="number">
/// <item><b>Claim.</b> The attempt-guarded claim stores this fire's instance id. When it changes
/// no row, the single recovery rule decides: a recovering fire that finds the row
/// <c>executing</c> at its attempt records <c>worker stopped during attempt N</c> and retries or
/// discards; every other fire (a duplicate, a stale attempt, a missing row, or a final
/// state) exits quietly.</item>
/// <item><b>Arguments.</b> An undeclared kind, an unknown argument version, or malformed
/// arguments cancel the job and record the reason.</item>
/// <item><b>Run.</b> The handler runs under a token cancelled by the scheduler's shutdown or by
/// the attempt's own one-hour timeout. Whatever the handler throws once the shutdown token is
/// cancelled, the runner writes nothing and surfaces a cancellation, so Quartz stores a
/// recovery firing; the timeout is an ordinary attempt failure.</item>
/// </list>
/// </summary>
[DisallowConcurrentExecution]
internal sealed class QueuedJobRunner(
    JobAttemptWriter writer,
    JobKindCatalog kinds,
    ActiveFires activeFires,
    IOperationsFaults faults,
    IServiceProvider services,
    TimeProvider time,
    ILoggerFactory loggers) : IJob
{
    /// <summary>Each attempt is cancelled cooperatively after this long (design Decision 6).</summary>
    public static readonly TimeSpan AttemptTimeout = TimeSpan.FromHours(1);

    public const string TimedOutError = "attempt timed out";

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var data = context.MergedJobDataMap;
        var jobId = data.GetLong(OperationsJobKeys.JobIdKey);
        var attempt = data.GetInt(OperationsJobKeys.AttemptKey);
        await faults.AtAsync(OperationsFaultPoint.BeforeFireRegistered, jobId, cancellationToken);
        using var active = activeFires.Track(context.FireInstanceId, jobId);

        // Job-state writes never take the shutdown token: a stop must not tear one in half.
        var row = await writer.TryClaimAsync(
            jobId,
            attempt,
            context.Scheduler.SchedulerInstanceId,
            context.FireInstanceId,
            CancellationToken.None);
        if (row is null)
        {
            await ApplyRecoveryRuleAsync(jobId, attempt, context.Recovering);
            return;
        }

        var claimed = new JobAttemptIdentity(row.Id, row.Kind, row.Queue, row.Attempt, row.MaxAttempts);
        TargetDiagnosticEvents.JobClaimed(_events, row.Id, row.Kind, row.Queue, row.Attempt, context.Recovering);
        var started = time.GetTimestamp();
        await faults.AtAsync(OperationsFaultPoint.AfterClaim, jobId, cancellationToken);

        var entry = kinds.Find(row.Kind);
        if (entry is null)
        {
            await CancelForArgumentsAsync(claimed, "unknown job kind");
            return;
        }

        if (row.ArgsVersion != entry.Kind.ArgsVersion)
        {
            await CancelForArgumentsAsync(
                claimed,
                string.Create(CultureInfo.InvariantCulture, $"unknown args_version {row.ArgsVersion}"));
            return;
        }

        using var timeout = new CancellationTokenSource(AttemptTimeout, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var completedInTransaction = await entry.Dispatch(
                services,
                entry.Registration.HandlerType,
                claimed,
                row.Args,
                (transaction, token) => writer.CompleteInTransactionAsync(claimed, transaction, token),
                linked.Token);

            if (!completedInTransaction)
            {
                await faults.AtAsync(OperationsFaultPoint.BeforeStandaloneCompletion, jobId, cancellationToken);
                if (!await writer.CompleteStandaloneAsync(claimed, CancellationToken.None))
                {
                    TargetDiagnosticEvents.JobAttemptLost(_events, row.Id, row.Kind, row.Queue, row.Attempt);
                    return;
                }
            }

            TargetDiagnosticEvents.JobCompleted(
                _events, row.Id, row.Kind, row.Queue, row.Attempt, time.GetElapsedTime(started).TotalMilliseconds);
        }
        catch (Exception exception) when (cancellationToken.IsCancellationRequested && exception is not OutOfMemoryException)
        {
            // The scheduler's shutdown, decided by its token rather than the exception type: a
            // handler may surface the cancellation as a database or HTTP error. No write at all,
            // and Quartz sees a cancellation, so it recovers the firing.
            TargetDiagnosticEvents.JobAttemptInterrupted(_events, row.Id, row.Kind, row.Queue, row.Attempt);
            if (exception is OperationCanceledException)
            {
                throw;
            }

            throw new OperationCanceledException("The worker stopped during the attempt.", exception, cancellationToken);
        }
        catch (JobAttemptLostException)
        {
            TargetDiagnosticEvents.JobAttemptLost(_events, row.Id, row.Kind, row.Queue, row.Attempt);
        }
        catch (InvalidJobArgumentsException exception)
        {
            await CancelForArgumentsAsync(claimed, exception.Message);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            await FailAsync(claimed, TimedOutError, "timed_out", started);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            await FailAsync(claimed, JobRows.Describe(exception), "failed", started);
        }
    }

    /// <summary>The single recovery rule, for a fire whose claim changed nothing.</summary>
    private async Task ApplyRecoveryRuleAsync(long jobId, int attempt, bool recovering)
    {
        if (recovering)
        {
            var current = await writer.ReadAsync(jobId, CancellationToken.None);
            if (current is { State: JobStates.Executing } && current.Attempt == attempt)
            {
                var identity = new JobAttemptIdentity(current.Id, current.Kind, current.Queue, attempt, current.MaxAttempts);
                var outcome = await writer.FailStandaloneAsync(identity, JobRows.StoppedAttempt(attempt), CancellationToken.None);
                if (outcome != FailureOutcome.Lost)
                {
                    TargetDiagnosticEvents.JobStoppedAttemptRecorded(
                        _events, current.Id, current.Kind, current.Queue, attempt, "recovering_fire");
                    TargetDiagnosticEvents.JobAttemptFailed(
                        _events, current.Id, current.Kind, current.Queue, attempt, "stopped", outcome == FailureOutcome.Discarded, 0);
                    return;
                }
            }

            TargetDiagnosticEvents.JobFireSkipped(_events, jobId, attempt, SkipOutcome(current, attempt));
            return;
        }

        TargetDiagnosticEvents.JobFireSkipped(_events, jobId, attempt, "duplicate");
    }

    /// <summary>
    /// Why a recovering fire changed nothing: <c>missing</c>, <c>final_state</c>,
    /// <c>attempt_moved_on</c> when the row's attempt is no longer the fire's (another path
    /// already recorded it, or a later attempt claimed the row), or <c>lost</c> when the stopped
    /// attempt's write found the row changed under it.
    /// </summary>
    private static string SkipOutcome(OperationsJob? current, int attempt) => current switch
    {
        null => "missing",
        { State: JobStates.Completed or JobStates.Cancelled or JobStates.Discarded } => "final_state",
        { State: JobStates.Executing } when current.Attempt == attempt => "lost",
        _ => "attempt_moved_on",
    };

    private async Task CancelForArgumentsAsync(JobAttemptIdentity attempt, string error)
    {
        if (await writer.CancelForArgumentsStandaloneAsync(attempt, error, CancellationToken.None))
        {
            TargetDiagnosticEvents.JobCancelled(_events, attempt.JobId, attempt.Kind, attempt.Queue, attempt.Attempt, "bad_arguments");
        }
        else
        {
            TargetDiagnosticEvents.JobAttemptLost(_events, attempt.JobId, attempt.Kind, attempt.Queue, attempt.Attempt);
        }
    }

    private async Task FailAsync(JobAttemptIdentity attempt, string error, string reason, long started)
    {
        var outcome = await writer.FailStandaloneAsync(attempt, error, CancellationToken.None);
        if (outcome == FailureOutcome.Lost)
        {
            TargetDiagnosticEvents.JobAttemptLost(_events, attempt.JobId, attempt.Kind, attempt.Queue, attempt.Attempt);
            return;
        }

        TargetDiagnosticEvents.JobAttemptFailed(
            _events,
            attempt.JobId,
            attempt.Kind,
            attempt.Queue,
            attempt.Attempt,
            reason,
            outcome == FailureOutcome.Discarded,
            time.GetElapsedTime(started).TotalMilliseconds);
    }
}
