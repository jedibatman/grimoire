using System.Data.Common;
using Grimoire.Server.Features.Analytics.Internal.Persistence;

namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// The stored capture sources. The app writes the first four; <see cref="System"/> stays in
/// the vocabulary for stored rows, and no path writes it.
/// </summary>
internal static class AnalyticsCaptureSources
{
    public const string CollectionCreate = "collection_create";
    public const string CollectionUpdate = "collection_update";
    public const string CollectionDelete = "collection_delete";
    public const string AnalyticsPage = "analytics_page";
    public const string System = "system";
}

/// <summary>
/// The fixed stage tokens of a failed capture. They are the only error text a capture
/// reports, and the retry handler records them as its attempt errors.
/// </summary>
internal static class AnalyticsCaptureStages
{
    /// <summary>The per-owner advisory lock could not be taken.</summary>
    public const string Lock = "lock";

    /// <summary>The collection read failed.</summary>
    public const string Read = "read";

    /// <summary>The collection reader answered unavailable; nothing was written.</summary>
    public const string CollectionUnavailable = "collection-unavailable";

    /// <summary>The header upsert, the position replacement, or the commit failed.</summary>
    public const string Write = "write";

    /// <summary>The caller's token was cancelled or the capture's own time bound ran out.</summary>
    public const string Cancelled = "cancelled";

    /// <summary>The analytics gate failed; nothing was read or written.</summary>
    public const string AnalyticsUnavailable = "analytics-unavailable";
}

internal enum AnalyticsSnapshotCaptureStatus
{
    /// <summary>The capture inserted the owner's header for the snapshot date.</summary>
    Captured,

    /// <summary>The header already existed and was refreshed in place, keeping its identifier and insertion time.</summary>
    Deduplicated,

    /// <summary>The capture rolled back at <see cref="AnalyticsSnapshotCaptureOutcome.FailureStage"/>; nothing changed.</summary>
    Failed,

    /// <summary>The analytics gate failed; nothing was read or written.</summary>
    Unavailable
}

/// <summary>One capture's outcome. No member carries the owner, a card field, or an amount.</summary>
/// <param name="Status">What the capture did.</param>
/// <param name="SnapshotDate">The UTC calendar date the capture resolved at its start.</param>
/// <param name="GroupCount">The grouped summaries read; <c>0</c> when the read did not complete.</param>
/// <param name="FailureStage">
/// An <see cref="AnalyticsCaptureStages"/> token for <see cref="AnalyticsSnapshotCaptureStatus.Failed"/>
/// and <see cref="AnalyticsSnapshotCaptureStatus.Unavailable"/>; otherwise <see langword="null"/>.
/// </param>
/// <param name="UnavailableState">
/// The gate's state for <see cref="AnalyticsSnapshotCaptureStatus.Unavailable"/>; otherwise <see langword="null"/>.
/// </param>
internal sealed record AnalyticsSnapshotCaptureOutcome(
    AnalyticsSnapshotCaptureStatus Status,
    DateOnly SnapshotDate,
    int GroupCount,
    string? FailureStage,
    AnalyticsState? UnavailableState)
{
    public bool Succeeded => Status is AnalyticsSnapshotCaptureStatus.Captured or AnalyticsSnapshotCaptureStatus.Deduplicated;
}

/// <summary>
/// Captures an owner's snapshot for the current UTC date. Every capture path calls it: the
/// collection observer subscriber, the dashboard load, and the retry job handler. One call:
/// <list type="number">
/// <item>resolves the snapshot date from the injected <see cref="TimeProvider"/> and consults
/// <see cref="IAnalyticsStateProbe"/>, answering
/// <see cref="AnalyticsSnapshotCaptureStatus.Unavailable"/> without a read or write when the
/// gate fails;</item>
/// <item>opens one <c>READ COMMITTED</c> transaction and takes the per-owner transaction-scoped
/// advisory lock, whose namespace differs from the collection owner lock's;</item>
/// <item>only then reads the owner's grouped summaries through the collection reader,
/// answering <see cref="AnalyticsCaptureStages.CollectionUnavailable"/> and writing nothing
/// when the reader is unavailable;</item>
/// <item>upserts the header from the same summaries (<c>captured</c> only when the row was
/// inserted), sets its update time to the capture time, and replaces its positions with one
/// position per key, merging groups that share a key;</item>
/// <item>calls <paramref name="completeJob"/>, when given, on the capture transaction as its
/// last write, then commits.</item>
/// </list>
/// Any failure rolls the whole capture back and answers
/// <see cref="AnalyticsSnapshotCaptureStatus.Failed"/> with its stage; the service throws only
/// for invalid arguments and for a <see cref="Operations.Contracts.JobAttemptLostException"/>
/// from <paramref name="completeJob"/>, which it rethrows after the rollback. It bounds itself
/// to 30 seconds on top of <paramref name="cancellationToken"/>, and either ending answers
/// <see cref="AnalyticsCaptureStages.Cancelled"/>. It emits the captured, deduplicated, and
/// capture-failed events; the callers emit the skipped and retry events and own the retry
/// enqueue. It never enqueues a job itself.
/// </summary>
internal interface IAnalyticsSnapshotCapture
{
    /// <param name="ownerId">The owner, always the current user or a retry job's user; the service trusts it.</param>
    /// <param name="source">An <see cref="AnalyticsCaptureSources"/> value other than <see cref="AnalyticsCaptureSources.System"/>.</param>
    /// <param name="completeJob">
    /// A retry job's completion (<c>JobExecution.CompleteAsync</c>), run on the capture
    /// transaction before commit; <see langword="null"/> outside a retry job.
    /// </param>
    /// <param name="cancellationToken">The request's or the job attempt's token.</param>
    Task<AnalyticsSnapshotCaptureOutcome> CaptureAsync(
        Guid ownerId,
        string source,
        Func<DbTransaction, CancellationToken, Task>? completeJob,
        CancellationToken cancellationToken);
}
