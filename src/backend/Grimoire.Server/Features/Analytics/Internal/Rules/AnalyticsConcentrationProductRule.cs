using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>One concentration row: the position and its share of the snapshot total.</summary>
internal sealed record AnalyticsConcentrationRow(AnalyticsPositionValues Position, ContextDecimal ShareOfTotal);

/// <summary>
/// The dashboard's value concentration: nothing unless the latest total is positive;
/// otherwise the priced positions in SQL order, each with its estimate safely divided by the
/// total (<see cref="AnalyticsDivisionProductRule"/>), sorted stably by estimate descending,
/// taking 5.
/// </summary>
internal sealed class AnalyticsConcentrationProductRule : IProductRule
{
    public const int Limit = 5;

    public static IReadOnlyList<AnalyticsConcentrationRow> Select(
        IReadOnlyList<AnalyticsPositionValues> latestPositions,
        decimal totalValueUsd,
        int limit = Limit)
    {
        ArgumentNullException.ThrowIfNull(latestPositions);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);

        if (totalValueUsd <= 0m)
        {
            return [];
        }

        return
        [
            .. latestPositions
                .Where(AnalyticsMovementProductRule.IsPriced)
                .Select(position => new AnalyticsConcentrationRow(
                    position,
                    AnalyticsDivisionProductRule.SafeDivide(position.EstimatedValueUsd, totalValueUsd)))
                .OrderByDescending(static row => row.Position.EstimatedValueUsd)
                .Take(limit)
        ];
    }
}
