using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// Captures the owner's current-day snapshot after every committed collection create,
/// update, or delete, inline and whatever the owner's tier, so the collection response
/// follows the capture. A closed analytics gate skips the capture and logs it. A failed
/// capture never claims a refresh: it enqueues the day's retry job, or shares the one already
/// waiting. Nothing it does reaches the collection mutation; the collection's own observer
/// backstop logs anything that still escapes.
/// </summary>
internal sealed class AnalyticsCaptureSubscriber(
    IAnalyticsSnapshotCapture capture,
    AnalyticsSnapshotRetryEnqueuer retries,
    TimeProvider time,
    ILogger<AnalyticsCaptureSubscriber> logger) : ICollectionMutationObserver
{
    public async Task OnCommittedAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken)
    {
        var source = SourceOf(kind);
        var started = time.GetTimestamp();
        AnalyticsSnapshotCaptureOutcome outcome;
        try
        {
            outcome = await capture.CaptureAsync(ownerId, source, completeJob: null, cancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The capture reports its failures as outcomes; anything it throws is still one.
            var snapshotDate = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
            DiagnosticEvents.AnalyticsSnapshotCaptureFailed(
                logger,
                source,
                AnalyticsCaptureStages.Write,
                snapshotDate,
                0,
                exception.GetType().Name,
                time.GetElapsedTime(started).TotalMilliseconds);
            outcome = new AnalyticsSnapshotCaptureOutcome(
                AnalyticsSnapshotCaptureStatus.Failed, snapshotDate, 0, AnalyticsCaptureStages.Write, null);
        }

        switch (outcome.Status)
        {
            case AnalyticsSnapshotCaptureStatus.Unavailable:
                DiagnosticEvents.AnalyticsSnapshotCaptureSkipped(
                    logger,
                    source,
                    AnalyticsStateTokens.ToToken(outcome.UnavailableState),
                    outcome.SnapshotDate,
                    0,
                    time.GetElapsedTime(started).TotalMilliseconds);
                return;
            case AnalyticsSnapshotCaptureStatus.Failed:
                await retries.EnqueueAsync(ownerId, outcome.SnapshotDate, source, outcome.GroupCount);
                return;
            default:
                return;
        }
    }

    public static string SourceOf(CollectionMutationKind kind) => kind switch
    {
        CollectionMutationKind.Create => AnalyticsCaptureSources.CollectionCreate,
        CollectionMutationKind.Update => AnalyticsCaptureSources.CollectionUpdate,
        CollectionMutationKind.Delete => AnalyticsCaptureSources.CollectionDelete,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}

/// <summary>The unavailable analytics states as the skipped event names them.</summary>
internal static class AnalyticsStateTokens
{
    public const string Absent = "absent";
    public const string Incompatible = "incompatible";

    public static string ToToken(AnalyticsState? state) =>
        state == AnalyticsState.Absent ? Absent : Incompatible;
}
