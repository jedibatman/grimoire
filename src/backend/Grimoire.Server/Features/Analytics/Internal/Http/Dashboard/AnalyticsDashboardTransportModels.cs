using System.Text.Json.Serialization;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Dashboard;

// POST /app-api/analytics/dashboard takes no body: the owner is always the current user.
// Raw decimals are strings in invariant notation with the stored scale; every *Display
// member is formatted in the caller's resolved display locale.

/// <summary>This request's own snapshot outcome.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AnalyticsSnapshotStatusToken>))]
internal enum AnalyticsSnapshotStatusToken
{
    /// <summary>The load captured today's snapshot and inserted its header.</summary>
    [JsonStringEnumMemberName("captured")]
    Captured,

    /// <summary>The load captured today's snapshot and refreshed an existing header.</summary>
    [JsonStringEnumMemberName("deduplicated")]
    Deduplicated,

    /// <summary>Today's snapshot already existed; the load wrote nothing.</summary>
    [JsonStringEnumMemberName("present")]
    Present
}

/// <summary>
/// <c>POST /app-api/analytics/dashboard</c>: the caller's own snapshot history and its
/// comparisons. A <c>200</c> always has a latest snapshot, because a load without one for
/// today captures first.
/// </summary>
/// <param name="SnapshotStatus">This request's snapshot outcome.</param>
/// <param name="History">The 30 most recent snapshots in chronological order, today's last.</param>
/// <param name="LatestSnapshot">The newest snapshot, the last of <paramref name="History"/>.</param>
/// <param name="ComparisonWindowReady">True when the history holds at least two snapshots.</param>
/// <param name="Movers">Up to five positions with a positive delta, largest first; empty unless the comparison window is ready.</param>
/// <param name="Losers">Up to five positions with a negative delta, largest drop first; empty unless the comparison window is ready.</param>
/// <param name="Concentration">Up to five priced positions by share of the latest total; empty unless that total is positive.</param>
/// <param name="Valuation">How fresh the latest snapshot's valuation is.</param>
internal sealed record AnalyticsDashboardResponse(
    AnalyticsSnapshotStatusToken SnapshotStatus,
    IReadOnlyList<AnalyticsDashboardSnapshot> History,
    AnalyticsDashboardSnapshot LatestSnapshot,
    bool ComparisonWindowReady,
    IReadOnlyList<AnalyticsDashboardMovement> Movers,
    IReadOnlyList<AnalyticsDashboardMovement> Losers,
    IReadOnlyList<AnalyticsDashboardConcentration> Concentration,
    AnalyticsDashboardValuation Valuation);

/// <summary>
/// One snapshot header: its date, total value, and the five counts. The date is unique per
/// owner, so it identifies the row.
/// </summary>
internal sealed record AnalyticsDashboardSnapshot(
    DateOnly SnapshotDate,
    string SnapshotDateDisplay,
    string TotalValueUsd,
    string TotalValueUsdDisplay,
    int TotalCopies,
    int UniqueCards,
    int PricedGroups,
    int MissingFinishGroups,
    int MissingPriceGroups);

/// <summary>
/// One mover or loser: the latest snapshot's priced position and its change since the prior
/// snapshot. A position new since the prior snapshot moves by its whole value.
/// <c>positionKey</c> identifies the position across snapshots; no copy identifier appears.
/// <c>finish</c> and <c>condition</c> are the stored tokens.
/// </summary>
internal sealed record AnalyticsDashboardMovement(
    string PositionKey,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string Finish,
    string Condition,
    string CurrentValueUsd,
    string CurrentValueUsdDisplay,
    string DeltaValueUsd,
    string DeltaValueUsdDisplay,
    DateOnly PreviousSnapshotDate,
    string PreviousSnapshotDateDisplay);

/// <summary>
/// One concentration row: a priced position of the latest snapshot and its share of that
/// snapshot's total. <c>shareOfTotal</c> is the quotient to 28 significant digits;
/// <c>shareOfTotalDisplay</c> is the locale-independent percentage (<c>12.5%</c>).
/// </summary>
internal sealed record AnalyticsDashboardConcentration(
    string PositionKey,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string Finish,
    string Condition,
    string EstimatedValueUsd,
    string EstimatedValueUsdDisplay,
    string ShareOfTotal,
    string ShareOfTotalDisplay);

/// <summary>
/// The latest snapshot's valuation freshness, computed at read time from persisted rows.
/// </summary>
/// <param name="CapturedAt">The latest snapshot's update time: the last time prices were applied.</param>
/// <param name="SnapshotDate">The latest snapshot's date.</param>
/// <param name="IsCurrentDay">True when <paramref name="SnapshotDate"/> is the current UTC date.</param>
/// <param name="Pricing">The catalog pricing freshness at read time.</param>
/// <param name="PricesChangedSinceCapture">True when a pricing refresh completed after <paramref name="CapturedAt"/>.</param>
internal sealed record AnalyticsDashboardValuation(
    DateTimeOffset CapturedAt,
    DateOnly SnapshotDate,
    bool IsCurrentDay,
    AnalyticsDashboardPricing Pricing,
    bool PricesChangedSinceCapture);

/// <summary>
/// The catalog pricing freshness: <c>fresh</c>, <c>stale</c>, or <c>missing</c>, and the
/// latest refresh's time (both <see langword="null"/> when <c>missing</c>).
/// </summary>
internal sealed record AnalyticsDashboardPricing(
    string Status,
    DateTimeOffset? RefreshedAt,
    string? RefreshedAtDisplay);
