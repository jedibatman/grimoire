using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>One concentration row: the position and its share of the snapshot total.</summary>
internal sealed record AnalyticsConcentrationRow(AnalyticsPositionValues Position, ElixirDecimal ShareOfTotal);

/// <summary>
/// Phoenix <c>Analytics.concentration_breakdown/2</c> (migrate-analytics design Decision 8):
/// nothing unless the latest total is positive (the <c>AnalyticsLive</c> <c>positive_decimal?</c>
/// gate; Phoenix's own rule refuses only zero); otherwise the priced positions in SQL order, each
/// with <c>safe_div(estimate, total)</c>, sorted stably by estimate descending, taking 5.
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
