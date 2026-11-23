using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Features.Collection.Contracts;
using static Grimoire.Server.IntegrationTests.Analytics.AnalyticsVectors;

namespace Grimoire.Server.IntegrationTests.Analytics;

/// <summary>
/// The position key (migrate-analytics design Decision 7) and capture assembly (Decision 5)
/// against Phoenix's <c>position_key/1</c>, <c>collection_stats_from_summaries/1</c>, and
/// <c>snapshot_position_attrs/2</c> golden vectors.
/// </summary>
public sealed class AnalyticsPositionRuleTests
{
    private static readonly Guid RepresentativeId = Guid.Parse("33333333-3333-4333-8333-333333333333");

    [Fact]
    public void PositionKeysMatchPhoenix()
    {
        var mismatches = new List<string>();
        foreach (var vector in Cases(PositionKeys, PositionKeyCases))
        {
            var input = vector.GetProperty("input");
            var identity = new AnalyticsPositionIdentity(
                Text(input, "catalogPrintId") is { } printId ? Guid.Parse(printId) : null,
                Text(input, "game")!,
                Text(input, "name"),
                Text(input, "setCode"),
                Text(input, "collectorNumber"),
                Text(input, "notes"),
                Text(input, "finish")!,
                Text(input, "condition")!);

            var expected = vector.GetProperty("key").GetString();
            var actual = AnalyticsPositionKeyProductRule.Compute(identity);
            var fromGroup = AnalyticsPositionKeyProductRule.Compute(AnalyticsPositionIdentity.FromGroup(Group(input)));
            if (actual != expected || fromGroup != expected)
            {
                mismatches.Add($"{Id(vector)}: expected {expected}, got {actual} and {fromGroup} from the group");
            }
        }

        Assert.Empty(mismatches);
    }

    [Fact]
    public void PositionKeyWritesThePrintIdInLowercase()
    {
        var upper = new AnalyticsPositionIdentity(Guid.Parse("0B0C8A3E-6F2D-4C47-9A3E-1D2F3A4B5C6D"), "mtg", "Lightning Bolt", "lea", "161", null, "nonfoil", "near_mint");
        var catalogPrint = PositionKeys.EnumerateArray().Single(vector => Id(vector) == "catalog-print");

        Assert.Equal(catalogPrint.GetProperty("key").GetString(), AnalyticsPositionKeyProductRule.Compute(upper));
    }

    [Fact]
    public void CaptureAssemblyMatchesPhoenix()
    {
        foreach (var vector in Cases(Dashboard("captureAssembly"), CaptureAssemblyCases))
        {
            var summaries = vector.GetProperty("summaries").EnumerateArray().ToArray();
            var assembly = AnalyticsCaptureAssemblyProductRule.Assemble([.. summaries.Select(Group)]);

            var header = vector.GetProperty("header");
            Assert.Equal(
                (Text(header, "totalValueUsd"), Int(header, "totalCopies"), Int(header, "uniqueCards"), Int(header, "pricedGroups"), Int(header, "missingFinishGroups"), Int(header, "missingPriceGroups")),
                (Normal(assembly.Header.TotalValueUsd), assembly.Header.TotalCopies, assembly.Header.UniqueCards, assembly.Header.PricedGroups, assembly.Header.MissingFinishGroups, assembly.Header.MissingPriceGroups));

            var expected = vector.GetProperty("positions").EnumerateArray().ToArray();
            Assert.Equal(expected.Length, assembly.Positions.Count);
            for (var index = 0; index < expected.Length; index++)
            {
                var position = assembly.Positions[index];
                var summary = summaries[index];
                Assert.Equal(
                    (Text(expected[index], "positionKey"), Text(expected[index], "valuationStatus"), Int(expected[index], "copyCount"), Text(expected[index], "unitPriceUsd"), Text(expected[index], "estimatedValueUsd")),
                    (position.PositionKey, position.ValuationStatus, position.CopyCount, Normal(position.UnitPriceUsd), Normal(position.EstimatedValueUsd)));
                Assert.Equal(
                    (Text(summary, "game"), Text(summary, "name"), Text(summary, "setCode"), Text(summary, "collectorNumber"), Text(summary, "catalogPrintId"), Text(summary, "finish"), Text(summary, "condition"), Text(summary, "notes")),
                    (position.Game, position.Name, position.SetCode, position.CollectorNumber, position.CatalogPrintId?.ToString("D"), position.Finish, position.Condition, position.Notes));
            }
        }
    }

    /// <summary>A collection group from a vector's summary; a missing status stays null, as Phoenix's nil.</summary>
    private static CollectionGroup Group(JsonElement summary) => new(
        RepresentativeId,
        Text(summary, "catalogPrintId") is { } printId ? Guid.Parse(printId) : null,
        Text(summary, "game")!,
        Text(summary, "name")!,
        Text(summary, "setCode"),
        Text(summary, "collectorNumber"),
        Text(summary, "finish")!,
        Text(summary, "condition")!,
        Text(summary, "notes"),
        summary.TryGetProperty("copyCount", out var copies) ? copies.GetInt32() : 1,
        AnalyticsVectors.Decimal(summary, "unitPriceUsd"),
        AnalyticsVectors.Decimal(summary, "estimatedValueUsd"),
        Text(summary, "valuationStatus")!);

    private static int Int(JsonElement element, string property) => element.GetProperty(property).GetInt32();
}
