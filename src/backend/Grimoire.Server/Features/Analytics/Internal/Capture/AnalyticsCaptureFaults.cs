namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// The places the capture failure-injection tests can stop, fail, or hold a capture.
/// Production registers <see cref="NoAnalyticsCaptureFaults"/>, which does nothing.
/// </summary>
internal enum AnalyticsCaptureFaultPoint
{
    /// <summary>The owner lock is held; the collection has not been read.</summary>
    AfterLock,

    /// <summary>The collection was read; nothing has been written.</summary>
    AfterRead,

    /// <summary>The header was upserted; the old positions are still in place.</summary>
    AfterHeaderUpsert,

    /// <summary>The new positions were written; a retry job's completion has not run.</summary>
    AfterPositions,

    /// <summary>Every write ran, including a retry job's completion; the transaction has not committed.</summary>
    BeforeCommit
}

/// <summary>The test-only seam, called at each <see cref="AnalyticsCaptureFaultPoint"/> with the owner.</summary>
internal interface IAnalyticsCaptureFaults
{
    ValueTask AtAsync(AnalyticsCaptureFaultPoint point, Guid ownerId, CancellationToken cancellationToken);
}

internal sealed class NoAnalyticsCaptureFaults : IAnalyticsCaptureFaults
{
    public ValueTask AtAsync(AnalyticsCaptureFaultPoint point, Guid ownerId, CancellationToken cancellationToken) =>
        ValueTask.CompletedTask;
}
