using System.Globalization;
using Grimoire.Server.Features.Analytics.Internal.Http.Usage;
using Grimoire.Server.Features.Analytics.Internal.Jobs;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Analytics.Internal.Usage;

/// <summary>One source's counts over the window and its newest rows of all time.</summary>
/// <param name="Count">Rows in the window.</param>
/// <param name="DistinctUsers">Distinct owners of those rows.</param>
/// <param name="LatestAt">The newest time in the window, or none.</param>
/// <param name="Recent">The newest rows, whatever their age.</param>
internal sealed record AnalyticsUsageSourceLoad<TRow>(
    int Count,
    int DistinctUsers,
    DateTimeOffset? LatestAt,
    IReadOnlyList<TRow> Recent);

/// <summary>The snapshot source: its refreshes and the retry job counts.</summary>
internal sealed record AnalyticsUsageSnapshotLoad(
    AnalyticsUsageSourceLoad<AnalyticsUsageSnapshotRow> Refreshes,
    AnalyticsUsageCaptureRetries CaptureRetries);

/// <summary>The product-event source of the usage route.</summary>
internal interface IAnalyticsUsageProductEventSource
{
    /// <summary>Events inserted at or after <paramref name="windowStart"/>, and the newest events of all time.</summary>
    Task<AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>> LoadAsync(
        DateTimeOffset windowStart,
        CancellationToken cancellationToken);
}

/// <summary>The snapshot source of the usage route.</summary>
internal interface IAnalyticsUsageSnapshotSource
{
    /// <summary>
    /// Snapshots updated at or after <paramref name="windowStart"/>, the newest refreshes of
    /// all time, and the retry job counts.
    /// </summary>
    Task<AnalyticsUsageSnapshotLoad> LoadAsync(DateTimeOffset windowStart, CancellationToken cancellationToken);
}

/// <summary>Window aggregates as one row.</summary>
internal sealed record AnalyticsUsageWindowRow(int Count, int DistinctUsers, DateTime? LatestAt);

/// <summary>
/// Reads <c>product_events</c>: the window by <c>inserted_at</c>, and the newest events by
/// <c>inserted_at</c> then <c>id</c>, descending. It reads the categorical fields and time
/// only, never metadata or the owner.
/// </summary>
internal sealed class AnalyticsUsageProductEventSource(IDbContextFactory<AnalyticsDbContext> contexts)
    : IAnalyticsUsageProductEventSource
{
    public async Task<AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>> LoadAsync(
        DateTimeOffset windowStart,
        CancellationToken cancellationToken)
    {
        var since = AnalyticsUsageTimes.Parameter(windowStart);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var window = await context.Database
            .SqlQuery<AnalyticsUsageWindowRow>($"""
                SELECT count(*)::integer AS "Count",
                       count(DISTINCT user_id)::integer AS "DistinctUsers",
                       max(inserted_at) AS "LatestAt"
                FROM public.product_events
                WHERE inserted_at >= {since}
                """)
            .SingleAsync(cancellationToken);
        var recent = await context.ProductEvents
            .AsNoTracking()
            .OrderByDescending(static productEvent => productEvent.InsertedAt)
            .ThenByDescending(static productEvent => productEvent.Id)
            .Take(AnalyticsUsageMergeProductRule.RecentActivityLimit)
            .Select(static productEvent => new
            {
                productEvent.EventName,
                productEvent.Surface,
                productEvent.DeviceClass,
                productEvent.AcquisitionContext,
                productEvent.ValueIntent,
                productEvent.InsertedAt
            })
            .ToListAsync(cancellationToken);

        return new AnalyticsUsageSourceLoad<AnalyticsUsageProductEventRow>(
            window.Count,
            window.DistinctUsers,
            AnalyticsUsageTimes.Utc(window.LatestAt),
            [
                .. recent.Select(static row => new AnalyticsUsageProductEventRow(
                    row.EventName,
                    row.Surface,
                    row.DeviceClass,
                    row.AcquisitionContext,
                    row.ValueIntent,
                    AnalyticsUsageTimes.Utc(row.InsertedAt)))
            ]);
    }
}

/// <summary>
/// Reads <c>collection_value_snapshots</c>: the window by <c>updated_at</c>, the newest
/// refreshes by <c>updated_at</c> then <c>id</c>, descending, without the owner; and the retry
/// job counts through <see cref="IJobReader"/>.
/// </summary>
internal sealed class AnalyticsUsageSnapshotSource(
    IDbContextFactory<AnalyticsDbContext> contexts,
    IJobReader jobs) : IAnalyticsUsageSnapshotSource
{
    private static readonly string[] WaitingStates = [JobStates.Available, JobStates.Scheduled, JobStates.Retryable];

    /// <summary>
    /// The four job counts run concurrently with the snapshot reads, each on its own
    /// connection, so the source fits its bound.
    /// </summary>
    public async Task<AnalyticsUsageSnapshotLoad> LoadAsync(DateTimeOffset windowStart, CancellationToken cancellationToken)
    {
        Task<int>[] waitingCounts =
        [
            .. WaitingStates.Select(state => jobs.CountAsync(AnalyticsSnapshotCaptureJobs.KindName, state, cancellationToken))
        ];
        var abandonedCount = jobs.CountAsync(AnalyticsSnapshotCaptureJobs.KindName, JobStates.Discarded, cancellationToken);
        var refreshes = LoadRefreshesAsync(windowStart, cancellationToken);

        await Task.WhenAll([.. waitingCounts, abandonedCount, refreshes]);

        return new AnalyticsUsageSnapshotLoad(
            await refreshes,
            new AnalyticsUsageCaptureRetries(waitingCounts.Sum(static count => count.Result), await abandonedCount));
    }

    private async Task<AnalyticsUsageSourceLoad<AnalyticsUsageSnapshotRow>> LoadRefreshesAsync(
        DateTimeOffset windowStart,
        CancellationToken cancellationToken)
    {
        var since = AnalyticsUsageTimes.Parameter(windowStart);
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var window = await context.Database
            .SqlQuery<AnalyticsUsageWindowRow>($"""
                SELECT count(*)::integer AS "Count",
                       count(DISTINCT user_id)::integer AS "DistinctUsers",
                       max(updated_at) AS "LatestAt"
                FROM public.collection_value_snapshots
                WHERE updated_at >= {since}
                """)
            .SingleAsync(cancellationToken);
        var recent = await context.Snapshots
            .AsNoTracking()
            .OrderByDescending(static snapshot => snapshot.UpdatedAt)
            .ThenByDescending(static snapshot => snapshot.Id)
            .Take(AnalyticsUsageMergeProductRule.RecentActivityLimit)
            .Select(static snapshot => new
            {
                snapshot.CaptureSource,
                snapshot.SnapshotDate,
                snapshot.UniqueCards,
                snapshot.PricedGroups,
                snapshot.MissingPriceGroups,
                snapshot.TotalValueUsd,
                snapshot.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        return new AnalyticsUsageSourceLoad<AnalyticsUsageSnapshotRow>(
            window.Count,
            window.DistinctUsers,
            AnalyticsUsageTimes.Utc(window.LatestAt),
            [
                .. recent.Select(static snapshot => new AnalyticsUsageSnapshotRow(
                    snapshot.CaptureSource,
                    snapshot.SnapshotDate,
                    snapshot.UniqueCards,
                    snapshot.PricedGroups,
                    snapshot.MissingPriceGroups,
                    snapshot.TotalValueUsd.ToString(CultureInfo.InvariantCulture),
                    AnalyticsUsageTimes.Utc(snapshot.UpdatedAt)))
            ]);
    }
}

/// <summary>Stored analytics times are UTC in <c>timestamp(0) without time zone</c> columns.</summary>
internal static class AnalyticsUsageTimes
{
    /// <summary>A <c>timestamp without time zone</c> parameter; an untyped one would be sent as <c>timestamptz</c>.</summary>
    public static NpgsqlParameter Parameter(DateTimeOffset value) =>
        new("since", NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(value.UtcDateTime, DateTimeKind.Unspecified) };

    public static DateTimeOffset Utc(DateTime stored) => new(DateTime.SpecifyKind(stored, DateTimeKind.Utc));

    public static DateTimeOffset? Utc(DateTime? stored) => stored is { } value ? Utc(value) : null;
}
