using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>The merged recent-activity feed and which usage sources failed.</summary>
internal sealed record AnalyticsUsageMerge<T>(
    IReadOnlyList<T> RecentActivity,
    bool Degraded,
    IReadOnlyList<string> ErrorSources);

/// <summary>
/// Phoenix <c>AdminLive.Index.load_usage_state/0</c>'s merge (migrate-analytics design
/// Decision 12): product-event rows, then snapshot rows, sorted stably newest first by
/// whole microseconds since the Unix epoch, a missing time sorting as <c>0</c>, taking 8. A
/// <see langword="null"/> source failed: it contributes no rows, marks the merge degraded,
/// and is named in <c>product_events</c>, <c>analytics_snapshots</c> order.
/// </summary>
internal sealed class AnalyticsUsageMergeProductRule : IProductRule
{
    public const int RecentActivityLimit = 8;
    public const string ProductEventsSource = "product_events";
    public const string AnalyticsSnapshotsSource = "analytics_snapshots";

    public static AnalyticsUsageMerge<T> Merge<T>(
        IReadOnlyList<T>? productEvents,
        IReadOnlyList<T>? analyticsSnapshots,
        Func<T, DateTimeOffset?> occurredAt,
        int limit = RecentActivityLimit)
    {
        ArgumentNullException.ThrowIfNull(occurredAt);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        var errorSources = new List<string>(2);
        if (productEvents is null)
        {
            errorSources.Add(ProductEventsSource);
        }

        if (analyticsSnapshots is null)
        {
            errorSources.Add(AnalyticsSnapshotsSource);
        }

        T[] recent =
        [
            .. (productEvents ?? []).Concat(analyticsSnapshots ?? [])
                .OrderByDescending(row => SortKey(occurredAt(row)))
                .Take(limit)
        ];

        return new AnalyticsUsageMerge<T>(recent, errorSources.Count > 0, errorSources);
    }

    /// <summary><c>DateTime.to_unix(occurred_at, :microsecond)</c>, or <c>0</c> without a time.</summary>
    public static long SortKey(DateTimeOffset? occurredAt)
    {
        if (occurredAt is not { } value)
        {
            return 0;
        }

        // Elixir times carry whole microseconds; drop finer ticks toward the past.
        var ticks = value.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks;
        var (quotient, remainder) = long.DivRem(ticks, TimeSpan.TicksPerMicrosecond);
        return remainder < 0 ? quotient - 1 : quotient;
    }
}
