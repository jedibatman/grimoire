using Grimoire.Server.Features.Analytics.Internal.Rules;

namespace Grimoire.Server.Features.Analytics.Internal.Capture;

/// <summary>
/// One stored position per position key. Two collection groups can share a key when their
/// fields differ only by whitespace the key trims and the collection does not, or in imported
/// rows. Such groups become one position whose copy count and estimated value are the sums,
/// and whose other fields are the first group's in the reader's order; an absent estimate
/// adds nothing, and the sum is absent only when every estimate is.
/// </summary>
internal static class AnalyticsCapturePositions
{
    public static IReadOnlyList<AnalyticsPositionValues> MergeByKey(IReadOnlyList<AnalyticsPositionValues> positions)
    {
        ArgumentNullException.ThrowIfNull(positions);

        var merged = new List<AnalyticsPositionValues>(positions.Count);
        var indexByKey = new Dictionary<string, int>(positions.Count, StringComparer.Ordinal);
        foreach (var position in positions)
        {
            if (indexByKey.TryGetValue(position.PositionKey, out var index))
            {
                var first = merged[index];
                merged[index] = first with
                {
                    CopyCount = first.CopyCount + position.CopyCount,
                    EstimatedValueUsd = Add(first.EstimatedValueUsd, position.EstimatedValueUsd)
                };
            }
            else
            {
                indexByKey.Add(position.PositionKey, merged.Count);
                merged.Add(position);
            }
        }

        return merged;
    }

    private static decimal? Add(decimal? left, decimal? right) =>
        left is { } a ? (right is { } b ? a + b : a) : right;
}
