using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Usage;

/// <summary>Whether a usage source loaded.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnalyticsUsageSourceStatus>))]
internal enum AnalyticsUsageSourceStatus
{
    [JsonStringEnumMemberName("ok")]
    Ok,

    /// <summary>
    /// The source threw or did not answer within 250 ms. Its counts are zero and its rows
    /// empty, and the view must not show them as zero activity.
    /// </summary>
    [JsonStringEnumMemberName("error")]
    Error
}

/// <summary>Which source a merged activity row came from.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnalyticsUsageActivitySource>))]
internal enum AnalyticsUsageActivitySource
{
    [JsonStringEnumMemberName("product_event")]
    ProductEvent,

    [JsonStringEnumMemberName("analytics_snapshot")]
    AnalyticsSnapshot
}

/// <summary>
/// <c>GET /app-api/admin/analytics/usage</c>: two independently loaded sources and their
/// merged feed. The seven-day window applies to the counts only; each source's recent rows
/// are its eight newest of all time.
/// </summary>
/// <param name="ProductEvents">The product-event source.</param>
/// <param name="AnalyticsSnapshots">The snapshot source and its retry counts.</param>
/// <param name="RecentActivity">Both sources' recent rows, newest first, taking 8; a failed source contributes none.</param>
internal sealed record AnalyticsUsageResponse(
    AnalyticsUsageProductEvents ProductEvents,
    AnalyticsUsageSnapshots AnalyticsSnapshots,
    IReadOnlyList<AnalyticsUsageActivity> RecentActivity);

/// <summary>
/// Product events: in the window, the event count, the distinct users, and the latest
/// insertion time; and the eight newest events of all time.
/// </summary>
internal sealed record AnalyticsUsageProductEvents(
    AnalyticsUsageSourceStatus Status,
    int Count,
    int DistinctUsers,
    DateTimeOffset? LatestAt,
    IReadOnlyList<AnalyticsUsageProductEventRow> Recent);

/// <summary>One product event: categorical fields and time only, no metadata value and no user identity.</summary>
internal sealed record AnalyticsUsageProductEventRow(
    string EventName,
    string Surface,
    string DeviceClass,
    string? AcquisitionContext,
    string? ValueIntent,
    DateTimeOffset OccurredAt);

/// <summary>
/// Snapshot refreshes: in the window (over update time), the refresh count, the distinct
/// users, and the latest update time; the eight newest refreshes of all time; and the retry
/// job counts.
/// </summary>
internal sealed record AnalyticsUsageSnapshots(
    AnalyticsUsageSourceStatus Status,
    int Count,
    int DistinctUsers,
    DateTimeOffset? LatestAt,
    IReadOnlyList<AnalyticsUsageSnapshotRow> Recent,
    AnalyticsUsageCaptureRetries CaptureRetries);

/// <summary>One snapshot refresh: no user identity. <c>occurredAt</c> is the header's update time.</summary>
internal sealed record AnalyticsUsageSnapshotRow(
    string CaptureSource,
    DateOnly SnapshotDate,
    int UniqueCards,
    int PricedGroups,
    int MissingPriceGroups,
    string TotalValueUsd,
    DateTimeOffset OccurredAt);

/// <summary>
/// The snapshot retry jobs: <c>waiting</c> counts <c>available</c>, <c>scheduled</c>, and
/// <c>retryable</c> jobs; <c>abandoned</c> counts <c>discarded</c> ones.
/// </summary>
internal sealed record AnalyticsUsageCaptureRetries(int Waiting, int Abandoned);

/// <summary>
/// One merged feed row: its source, its time, and exactly one of the two row shapes, the
/// one <paramref name="Source"/> names.
/// </summary>
internal sealed record AnalyticsUsageActivity(
    AnalyticsUsageActivitySource Source,
    DateTimeOffset OccurredAt,
    AnalyticsUsageProductEventRow? ProductEvent,
    AnalyticsUsageSnapshotRow? AnalyticsSnapshot);
