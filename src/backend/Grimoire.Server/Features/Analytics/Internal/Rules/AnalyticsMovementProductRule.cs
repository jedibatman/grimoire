using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>Movers sort descending; losers ascending.</summary>
internal enum AnalyticsMovementDirection
{
    Movers,
    Losers
}

/// <summary>
/// One compared position: its current value, the matching priced prior value, the delta,
/// and the prior snapshot's date (present whenever a prior snapshot exists).
/// </summary>
internal sealed record AnalyticsMovementRow(
    AnalyticsPositionValues Position,
    decimal CurrentValueUsd,
    decimal? PreviousValueUsd,
    decimal DeltaValueUsd,
    DateOnly? PreviousSnapshotDate);

/// <summary>
/// The dashboard's movers and losers. <see cref="Query"/> takes the latest snapshot's
/// priced positions in SQL order (<c>estimated_value_usd DESC NULLS FIRST, position_key</c>),
/// compares each with the prior snapshot's priced position of the same key (a new position
/// moves by its whole value), sorts stably by delta then current value, and takes 15.
/// <see cref="Shown"/> keeps rows with a prior snapshot and a positive (movers) or negative
/// (losers) delta, and takes 5. Both sorts are stable, so rows with equal sort keys keep
/// their SQL order.
/// </summary>
internal sealed class AnalyticsMovementProductRule : IProductRule
{
    public const int QueryLimit = 15;
    public const int ShownLimit = 5;

    public static IReadOnlyList<AnalyticsMovementRow> Query(
        IReadOnlyList<AnalyticsPositionValues> latestPositions,
        IReadOnlyList<AnalyticsPositionValues> priorPositions,
        DateOnly? priorSnapshotDate,
        AnalyticsMovementDirection direction,
        int limit = QueryLimit)
    {
        ArgumentNullException.ThrowIfNull(latestPositions);
        ArgumentNullException.ThrowIfNull(priorPositions);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        // A repeated key keeps its last position.
        var priorByKey = new Dictionary<string, AnalyticsPositionValues>(StringComparer.Ordinal);
        foreach (var prior in priorPositions)
        {
            priorByKey[prior.PositionKey] = prior;
        }

        var rows = latestPositions
            .Where(IsPriced)
            .Select(position =>
            {
                var previous = priorByKey.TryGetValue(position.PositionKey, out var prior) && IsPriced(prior)
                    ? prior.EstimatedValueUsd
                    : null;
                var current = position.EstimatedValueUsd ?? 0m;
                return new AnalyticsMovementRow(position, current, previous, previous is { } value ? current - value : current, priorSnapshotDate);
            });

        var sorted = direction == AnalyticsMovementDirection.Movers
            ? rows.OrderByDescending(static row => row.DeltaValueUsd).ThenByDescending(static row => row.CurrentValueUsd)
            : rows.OrderBy(static row => row.DeltaValueUsd).ThenBy(static row => row.CurrentValueUsd);

        return [.. sorted.Take(limit)];
    }

    public static IReadOnlyList<AnalyticsMovementRow> Shown(
        IReadOnlyList<AnalyticsMovementRow> queried,
        AnalyticsMovementDirection direction,
        int limit = ShownLimit)
    {
        ArgumentNullException.ThrowIfNull(queried);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        return
        [
            .. queried
                .Where(row => row.PreviousSnapshotDate is not null
                    && (direction == AnalyticsMovementDirection.Movers ? row.DeltaValueUsd > 0m : row.DeltaValueUsd < 0m))
                .Take(limit)
        ];
    }

    /// <summary>A priced position: status <c>priced</c> with an estimate.</summary>
    public static bool IsPriced(AnalyticsPositionValues position)
    {
        ArgumentNullException.ThrowIfNull(position);
        return position.ValuationStatus == AnalyticsValuationStatuses.Priced && position.EstimatedValueUsd is not null;
    }
}
