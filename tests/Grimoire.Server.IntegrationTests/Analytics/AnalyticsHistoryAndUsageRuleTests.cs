using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using static Grimoire.Server.IntegrationTests.Analytics.AnalyticsVectors;

namespace Grimoire.Server.IntegrationTests.Analytics;

/// <summary>
/// History ordering (migrate-analytics design Decision 8), which the vectors leave to the
/// database differential, and the usage merge (Decision 12) against Phoenix's
/// <c>AdminLive.Index.load_usage_state/0</c> golden vectors.
/// </summary>
public sealed class AnalyticsHistoryAndUsageRuleTests
{
    private static readonly AnalyticsSnapshotHeaderValues Values = new(0m, 0, 0, 0, 0, 0);
    private static readonly DateTimeOffset Noon = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Pairs that differ in one byte with its high bit set, in each of the uuid's fields;
    /// PostgreSQL orders them by unsigned bytes in text order, so the right one is greater.
    /// </summary>
    public static TheoryData<string, string> UuidOrderPairs => new()
    {
        { "7fffffff-0000-4000-8000-000000000000", "80000000-0000-4000-8000-000000000000" },
        { "00000000-7fff-4000-8000-000000000000", "00000000-8000-4000-8000-000000000000" },
        { "00000000-0000-7fff-8000-000000000000", "00000000-0000-8000-8000-000000000000" },
        { "00000000-0000-4000-7fff-000000000000", "00000000-0000-4000-8000-000000000000" },
        { "00000000-0000-4000-8000-7fffffffffff", "00000000-0000-4000-8000-800000000000" },
        { "000000ff-0000-4000-8000-000000000000", "00000100-0000-4000-8000-000000000000" },
        { "ffffffff-ffff-4fff-bfff-fffffffffffe", "ffffffff-ffff-4fff-bfff-ffffffffffff" }
    };

    [Theory]
    [MemberData(nameof(UuidOrderPairs))]
    public void UuidsCompareAsPostgreSqlDoes(string lower, string higher)
    {
        Assert.True(string.CompareOrdinal(lower, higher) < 0);
        Assert.True(AnalyticsHistoryProductRule.ComparePostgreSqlUuid(Guid.Parse(lower), Guid.Parse(higher)) < 0);
        Assert.True(AnalyticsHistoryProductRule.ComparePostgreSqlUuid(Guid.Parse(higher), Guid.Parse(lower)) > 0);
        Assert.Equal(0, AnalyticsHistoryProductRule.ComparePostgreSqlUuid(Guid.Parse(lower), Guid.Parse(lower)));
    }

    [Fact]
    public void HistoryOrdersByDateThenUpdateTimeThenUuidDescending()
    {
        var older = Header("00000000-0000-4000-8000-000000000009", new DateOnly(2026, 11, 18), Noon.AddHours(9));
        var sameDayEarly = Header("ffffffff-0000-4000-8000-000000000000", new DateOnly(2026, 11, 19), Noon);
        var sameTimeLowId = Header("7fffffff-0000-4000-8000-000000000000", new DateOnly(2026, 11, 19), Noon.AddHours(1));
        var sameTimeHighId = Header("80000000-0000-4000-8000-000000000000", new DateOnly(2026, 11, 19), Noon.AddHours(1));
        var newest = Header("00000000-0000-4000-8000-000000000001", new DateOnly(2026, 11, 20), Noon.AddHours(-11));

        var ordered = AnalyticsHistoryProductRule.OrderNewestFirst([older, sameTimeLowId, newest, sameDayEarly, sameTimeHighId]);

        Assert.Equal([newest, sameTimeHighId, sameTimeLowId, sameDayEarly, older], ordered);
        Assert.Equal([older, sameDayEarly, sameTimeLowId, sameTimeHighId, newest], AnalyticsHistoryProductRule.Window(ordered));
    }

    [Fact]
    public void HistoryWindowKeepsTheThirtyNewestInChronologicalOrder()
    {
        var headers = Enumerable.Range(1, 35)
            .Select(day => Header($"00000000-0000-4000-8000-{day:D12}", new DateOnly(2026, 10, 1).AddDays(day), Noon))
            .Reverse()
            .ToArray();

        var window = AnalyticsHistoryProductRule.Window(headers);

        Assert.Equal(AnalyticsHistoryProductRule.HistoryLimit, window.Count);
        Assert.Equal(new DateOnly(2026, 10, 7), window[0].SnapshotDate);
        Assert.Equal(new DateOnly(2026, 11, 5), window[^1].SnapshotDate);
        Assert.True(window.Zip(window.Skip(1)).All(pair => pair.First.SnapshotDate < pair.Second.SnapshotDate));
    }

    [Fact]
    public void LatestAndPriorFollowPhoenix()
    {
        Assert.Null(AnalyticsHistoryProductRule.Latest([]));

        var only = Header("00000000-0000-4000-8000-000000000001", new DateOnly(2026, 11, 20), Noon);
        Assert.Same(only, AnalyticsHistoryProductRule.Latest([only]));
        Assert.Null(AnalyticsHistoryProductRule.Prior([only], only));

        var twoDaysAgo = Header("00000000-0000-4000-8000-000000000002", new DateOnly(2026, 11, 18), Noon.AddHours(5));
        var yesterday = Header("00000000-0000-4000-8000-000000000003", new DateOnly(2026, 11, 19), Noon);
        var headers = new[] { twoDaysAgo, only, yesterday };

        var latest = AnalyticsHistoryProductRule.Latest(headers);
        Assert.Same(only, latest);
        Assert.Same(yesterday, AnalyticsHistoryProductRule.Prior(headers, latest!));
        Assert.Same(twoDaysAgo, AnalyticsHistoryProductRule.Prior(headers, yesterday));
        Assert.Null(AnalyticsHistoryProductRule.Prior(headers, twoDaysAgo));
    }

    [Fact]
    public void UsageMergeMatchesPhoenix()
    {
        foreach (var vector in Cases(Dashboard("usageMerge"), UsageMergeCases))
        {
            var merge = AnalyticsUsageMergeProductRule.Merge(
                Rows(vector.GetProperty("productEvents"), "product_event"),
                Rows(vector.GetProperty("analyticsSnapshots"), "analytics_snapshot"),
                static row => row.OccurredAt);

            var expected = vector.GetProperty("recentActivity").EnumerateArray()
                .Select(row => $"{Text(row, "source")}:{Text(row, "id")}")
                .ToArray();
            Assert.Equal(expected, merge.RecentActivity.Select(static row => $"{row.Source}:{row.Id}").ToArray());
            Assert.Equal(vector.GetProperty("degraded").GetBoolean(), merge.Degraded);
            Assert.Equal(
                vector.GetProperty("errorSources").EnumerateArray().Select(static source => source.GetString()!).ToArray(),
                merge.ErrorSources);
        }
    }

    [Fact]
    public void UsageSortKeysAreWholeMicroseconds()
    {
        Assert.Equal(0, AnalyticsUsageMergeProductRule.SortKey(null));
        Assert.Equal(0, AnalyticsUsageMergeProductRule.SortKey(DateTimeOffset.UnixEpoch));
        Assert.Equal(1, AnalyticsUsageMergeProductRule.SortKey(DateTimeOffset.UnixEpoch.AddTicks(19)));
        Assert.Equal(-1, AnalyticsUsageMergeProductRule.SortKey(DateTimeOffset.UnixEpoch.AddTicks(-1)));
        Assert.Equal(
            AnalyticsUsageMergeProductRule.SortKey(Noon.AddTicks(10)),
            AnalyticsUsageMergeProductRule.SortKey(Noon.AddTicks(19)));
    }

    private static AnalyticsSnapshotHeader Header(string id, DateOnly date, DateTimeOffset updatedAt) =>
        new(Guid.Parse(id), date, updatedAt, Values, "analytics_page");

    /// <summary>A source's rows, or null when the vector says the source failed.</summary>
    private static UsageRow[]? Rows(JsonElement source, string name) =>
        source.TryGetProperty("fails", out _)
            ? null
            :
            [
                .. source.GetProperty("recentActivity").EnumerateArray().Select(row => new UsageRow(
                    name,
                    Text(row, "id")!,
                    Text(row, "occurredAt") is { } at
                        ? DateTimeOffset.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                        : null))
            ];

    private sealed record UsageRow(string Source, string Id, DateTimeOffset? OccurredAt);
}
