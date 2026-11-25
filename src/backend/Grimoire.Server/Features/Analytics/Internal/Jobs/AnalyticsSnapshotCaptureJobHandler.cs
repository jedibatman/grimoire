using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Analytics.Internal.Jobs;

/// <summary>
/// Runs <c>analytics.snapshot_capture</c> in the worker. A retry whose snapshot date is no
/// longer the current UTC date, or whose user no longer exists, completes without capturing.
/// Otherwise it captures with the original source and completes the job on the capture's
/// transaction, so the snapshot and the completion commit together. A closed analytics gate
/// or a failed capture fails the attempt, so the job retries; the error it records is only a
/// fixed stage token.
/// </summary>
internal sealed class AnalyticsSnapshotCaptureJobHandler(
    IAnalyticsSnapshotCapture capture,
    IAccountAccessDirectory accounts,
    TimeProvider time,
    ILogger<AnalyticsSnapshotCaptureJobHandler> logger) : IJobHandler<AnalyticsSnapshotCaptureJobArgs>
{
    public async Task HandleAsync(JobExecution<AnalyticsSnapshotCaptureJobArgs> execution, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(execution);

        var args = execution.Args;
        if (args.UserId == Guid.Empty)
        {
            throw new InvalidJobArgumentsException("malformed arguments at $.user_id");
        }

        if (!AnalyticsSnapshotCapture.IsWritableSource(args.Source))
        {
            throw new InvalidJobArgumentsException("malformed arguments at $.source");
        }

        var started = time.GetTimestamp();
        if (args.SnapshotDate != DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime))
        {
            DiagnosticEvents.AnalyticsSnapshotRetryExpired(
                logger, args.Source, args.SnapshotDate, 0, time.GetElapsedTime(started).TotalMilliseconds);
            return;
        }

        AccountAccessSubject? user;
        try
        {
            user = await accounts.GetAsync(args.UserId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new AnalyticsSnapshotRetryException(AnalyticsCaptureStages.Read, exception);
        }

        if (user is null)
        {
            DiagnosticEvents.AnalyticsSnapshotRetryUserMissing(
                logger, args.Source, args.SnapshotDate, 0, time.GetElapsedTime(started).TotalMilliseconds);
            return;
        }

        var outcome = await capture.CaptureAsync(args.UserId, args.Source, execution.CompleteAsync, cancellationToken);
        switch (outcome.Status)
        {
            case AnalyticsSnapshotCaptureStatus.Captured or AnalyticsSnapshotCaptureStatus.Deduplicated:
                return;
            case AnalyticsSnapshotCaptureStatus.Unavailable:
                DiagnosticEvents.AnalyticsSnapshotCaptureSkipped(
                    logger,
                    args.Source,
                    AnalyticsStateTokens.ToToken(outcome.UnavailableState),
                    outcome.SnapshotDate,
                    0,
                    time.GetElapsedTime(started).TotalMilliseconds);
                throw new AnalyticsSnapshotRetryException(AnalyticsCaptureStages.AnalyticsUnavailable);
            default:
                throw new AnalyticsSnapshotRetryException(outcome.FailureStage ?? AnalyticsCaptureStages.Write);
        }
    }
}

/// <summary>
/// A failed retry attempt. Its message is only an <see cref="AnalyticsCaptureStages"/> token,
/// the text the job records as its attempt error; an inner exception is never recorded.
/// </summary>
internal sealed class AnalyticsSnapshotRetryException : Exception
{
    public AnalyticsSnapshotRetryException()
        : base(AnalyticsCaptureStages.Write)
    {
    }

    public AnalyticsSnapshotRetryException(string stage)
        : base(stage)
    {
    }

    public AnalyticsSnapshotRetryException(string stage, Exception innerException)
        : base(stage, innerException)
    {
    }
}
