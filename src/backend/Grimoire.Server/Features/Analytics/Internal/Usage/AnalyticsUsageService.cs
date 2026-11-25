using Grimoire.Server.Features.Analytics.Internal.Http.Usage;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Analytics.Internal.Usage;

/// <summary>The usage answer, or the closed analytics state that refused it.</summary>
internal sealed record AnalyticsUsageResult(AnalyticsUsageResponse? Usage, AnalyticsState State);

/// <summary>
/// The console's usage section. After the analytics gate, the product-event and snapshot
/// sources load concurrently, each within <see cref="SourceBudget"/>: a source that throws or
/// runs over is abandoned, logged by name, and answered as <c>error</c> with zeroed fields and
/// no rows, while the other still answers. The merged feed takes both sources' recent rows,
/// newest first, taking 8. The window applies to the counts only.
/// </summary>
internal sealed class AnalyticsUsageService(
    IAnalyticsStateProbe probe,
    IAnalyticsUsageProductEventSource productEvents,
    IAnalyticsUsageSnapshotSource snapshots,
    TimeProvider time,
    ILogger<AnalyticsUsageService> logger)
{
    /// <summary>Each source's bound, the console's signal-evidence bound.</summary>
    public static readonly TimeSpan SourceBudget = TimeSpan.FromMilliseconds(250);

    /// <summary>The window of the counts, ending at the request.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromDays(7);

    private const string FailedOutcome = "failed";
    private const string TimedOutOutcome = "timed_out";

    private static readonly AnalyticsUsageProductEvents FailedProductEvents =
        new(AnalyticsUsageSourceStatus.Error, 0, 0, null, []);

    private static readonly AnalyticsUsageSnapshots FailedSnapshots =
        new(AnalyticsUsageSourceStatus.Error, 0, 0, null, [], new AnalyticsUsageCaptureRetries(0, 0));

    public async Task<AnalyticsUsageResult> LoadAsync(CancellationToken cancellationToken)
    {
        var state = await probe.ObserveAsync(cancellationToken);
        if (!state.IsAvailable)
        {
            return new AnalyticsUsageResult(null, state.State);
        }

        var windowStart = time.GetUtcNow() - Window;
        var eventsTask = LoadBoundedAsync(
            AnalyticsUsageMergeProductRule.ProductEventsSource,
            token => productEvents.LoadAsync(windowStart, token),
            cancellationToken);
        var snapshotsTask = LoadBoundedAsync(
            AnalyticsUsageMergeProductRule.AnalyticsSnapshotsSource,
            token => snapshots.LoadAsync(windowStart, token),
            cancellationToken);

        // Both are awaited together, so a caller cancellation observes both tasks.
        await Task.WhenAll(eventsTask, snapshotsTask);
        var events = await eventsTask;
        var refreshes = await snapshotsTask;

        var eventSection = events is null
            ? FailedProductEvents
            : new AnalyticsUsageProductEvents(
                AnalyticsUsageSourceStatus.Ok,
                events.Count,
                events.DistinctUsers,
                events.LatestAt,
                events.Recent);
        var snapshotSection = refreshes is null
            ? FailedSnapshots
            : new AnalyticsUsageSnapshots(
                AnalyticsUsageSourceStatus.Ok,
                refreshes.Refreshes.Count,
                refreshes.Refreshes.DistinctUsers,
                refreshes.Refreshes.LatestAt,
                refreshes.Refreshes.Recent,
                refreshes.CaptureRetries);

        var merged = AnalyticsUsageMergeProductRule.Merge<AnalyticsUsageActivity>(
            events is null
                ? null
                : [.. events.Recent.Select(static row => new AnalyticsUsageActivity(
                    AnalyticsUsageActivitySource.ProductEvent,
                    row.OccurredAt,
                    row,
                    null))],
            refreshes is null
                ? null
                : [.. refreshes.Refreshes.Recent.Select(static row => new AnalyticsUsageActivity(
                    AnalyticsUsageActivitySource.AnalyticsSnapshot,
                    row.OccurredAt,
                    null,
                    row))],
            static activity => activity.OccurredAt);

        return new AnalyticsUsageResult(
            new AnalyticsUsageResponse(eventSection, snapshotSection, merged.RecentActivity),
            AnalyticsState.Available);
    }

    /// <summary>
    /// The source's answer within <see cref="SourceBudget"/>, or <see langword="null"/> when it
    /// throws or runs over. A slow source is signalled to stop and abandoned without waiting
    /// for it, and its late outcome is still observed. Only the caller's own cancellation
    /// propagates.
    /// </summary>
    private async Task<T?> LoadBoundedAsync<T>(
        string source,
        Func<CancellationToken, Task<T>> load,
        CancellationToken cancellationToken)
        where T : class
    {
        var started = time.GetTimestamp();
        var abandon = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task<T> loading;
        try
        {
            loading = load(abandon.Token);
        }
        catch (Exception exception) when (!IsCallerCancellation(exception, cancellationToken))
        {
            abandon.Dispose();
            DiagnosticEvents.AnalyticsUsageSourceFailed(logger, source, FailedOutcome, Elapsed(started));
            return null;
        }
        catch
        {
            abandon.Dispose();
            throw;
        }

        try
        {
            var answer = await loading.WaitAsync(SourceBudget, time, cancellationToken);
            abandon.Dispose();
            return answer;
        }
        catch (TimeoutException)
        {
            Abandon(loading, abandon, abandon.CancelAsync());
            DiagnosticEvents.AnalyticsUsageSourceFailed(logger, source, TimedOutOutcome, Elapsed(started));
            return null;
        }
        catch (Exception exception) when (IsCallerCancellation(exception, cancellationToken))
        {
            // The linked source is already cancelled with the caller.
            Abandon(loading, abandon, Task.CompletedTask);
            throw;
        }
        catch (Exception)
        {
            abandon.Dispose();
            DiagnosticEvents.AnalyticsUsageSourceFailed(logger, source, FailedOutcome, Elapsed(started));
            return null;
        }
    }

    /// <summary>
    /// Observes an abandoned source's late failure, so it never surfaces as an unobserved task
    /// exception, and disposes its cancellation source once both the source and the
    /// cancellation callbacks are done.
    /// </summary>
    private static void Abandon(Task loading, CancellationTokenSource abandon, Task cancelling)
    {
        _ = loading.ContinueWith(
            static task => _ = task.Exception,
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        _ = Task.WhenAll(loading, cancelling).ContinueWith(
            static (task, state) =>
            {
                _ = task.Exception;
                ((CancellationTokenSource)state!).Dispose();
            },
            abandon,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static bool IsCallerCancellation(Exception exception, CancellationToken cancellationToken) =>
        exception is OperationCanceledException && cancellationToken.IsCancellationRequested;

    private double Elapsed(long started) => time.GetElapsedTime(started).TotalMilliseconds;
}
