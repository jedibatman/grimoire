using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>The stored valuation statuses, Phoenix's <c>valuation_status</c> atoms.</summary>
internal static class AnalyticsValuationStatuses
{
    public const string Priced = "priced";
    public const string MissingFinish = "missing_finish";
    public const string MissingPrice = "missing_price";
}

/// <summary>A snapshot header's six aggregates, with Phoenix's names.</summary>
internal sealed record AnalyticsSnapshotHeaderValues(
    decimal TotalValueUsd,
    int TotalCopies,
    int UniqueCards,
    int PricedGroups,
    int MissingFinishGroups,
    int MissingPriceGroups);

/// <summary>One stored snapshot position: the group's fields, its key, and its valuation.</summary>
internal sealed record AnalyticsPositionValues(
    string PositionKey,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes,
    int CopyCount,
    string ValuationStatus,
    decimal? UnitPriceUsd,
    decimal? EstimatedValueUsd);

/// <summary>A capture's header aggregates and positions, computed from one grouped read.</summary>
internal sealed record AnalyticsCaptureAssembly(
    AnalyticsSnapshotHeaderValues Header,
    IReadOnlyList<AnalyticsPositionValues> Positions);

/// <summary>
/// Phoenix <c>Collection.collection_stats_from_summaries/1</c> and
/// <c>Analytics.snapshot_position_attrs/2</c> (migrate-analytics design Decision 5): the
/// header and the positions from the same groups. The total adds the present estimates from
/// <c>0</c>, keeping the scale <see cref="decimal"/> addition produces exactly as
/// <c>Decimal.add/2</c> does (<c>4.9500 + 0.25</c> is <c>5.2000</c>). A group without a
/// status counts in no status aggregate, while its position stores <c>missing_price</c>, as
/// Phoenix does.
/// </summary>
internal sealed class AnalyticsCaptureAssemblyProductRule : IProductRule
{
    public static AnalyticsCaptureAssembly Assemble(IReadOnlyList<CollectionGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var total = 0m;
        int copies = 0, priced = 0, missingFinish = 0, missingPrice = 0;
        var positions = new List<AnalyticsPositionValues>(groups.Count);
        foreach (var group in groups)
        {
            ArgumentNullException.ThrowIfNull(group);

            copies += group.CopyCount;
            if (group.EstimatedValueUsd is { } estimate)
            {
                total += estimate;
            }

            switch (group.ValuationStatus)
            {
                case AnalyticsValuationStatuses.Priced:
                    priced++;
                    break;
                case AnalyticsValuationStatuses.MissingFinish:
                    missingFinish++;
                    break;
                case AnalyticsValuationStatuses.MissingPrice:
                    missingPrice++;
                    break;
            }

            positions.Add(new AnalyticsPositionValues(
                AnalyticsPositionKeyProductRule.Compute(AnalyticsPositionIdentity.FromGroup(group)),
                group.Game,
                group.Name,
                group.SetCode,
                group.CollectorNumber,
                group.CatalogPrintId,
                group.Finish,
                group.Condition,
                group.Notes,
                group.CopyCount,
                group.ValuationStatus ?? AnalyticsValuationStatuses.MissingPrice,
                group.UnitPriceUsd,
                group.EstimatedValueUsd));
        }

        var header = new AnalyticsSnapshotHeaderValues(total, copies, groups.Count, priced, missingFinish, missingPrice);
        return new AnalyticsCaptureAssembly(header, positions);
    }
}
