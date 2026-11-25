using System.Globalization;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.SeedPosition;

namespace Grimoire.Server.IntegrationTests.Analytics.Dashboards;

/// <summary>
/// The dashboard contract over a seeded history, with the load capture through the capture
/// double: history, movement, concentration, the representation of decimals and display
/// values, and the member shape.
/// </summary>
[Collection(AnalyticsDashboardPostgreSqlTestGroup.Name)]
public sealed class DashboardContractPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// With yesterday's snapshot only, the load captures today's with source
    /// <c>analytics_page</c>, reports <c>captured</c> with today last, and compares the two:
    /// a position that rose is a mover and one that fell a loser, with signed displays.
    /// </summary>
    [Fact]
    public async Task ALoadWithoutTodaysSnapshotCapturesItAndComparesWithThePriorDay()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-capture@example.test");
        var yesterday = host.Today.AddDays(-1);
        await host.SeedAsync(owner, yesterday, [Priced("Cyclonic Rift", "10.00"), Priced("Arcane Signet", "10.00", 2)]);
        host.Capture.Positions = [Priced("Cyclonic Rift", "30.00", 3), Priced("Arcane Signet", "5.00")];

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal("captured", root.GetProperty("snapshotStatus").GetString());
        Assert.Equal([(owner, "analytics_page", false)], host.Capture.Calls);
        Assert.Equal([Iso(yesterday), Iso(host.Today)], Dates(root.GetProperty("history")));
        Assert.True(root.GetProperty("comparisonWindowReady").GetBoolean());

        var latest = root.GetProperty("latestSnapshot");
        Assert.Equal(Iso(host.Today), latest.GetProperty("snapshotDate").GetString());
        Assert.Equal(UsDate(host.Today), latest.GetProperty("snapshotDateDisplay").GetString());
        Assert.Equal("35.00", latest.GetProperty("totalValueUsd").GetString());
        Assert.Equal("$35.00", latest.GetProperty("totalValueUsdDisplay").GetString());
        Assert.Equal(4, latest.GetProperty("totalCopies").GetInt32());
        Assert.Equal(2, latest.GetProperty("uniqueCards").GetInt32());
        Assert.Equal(2, latest.GetProperty("pricedGroups").GetInt32());
        Assert.Equal(latest.GetRawText(), root.GetProperty("history")[1].GetRawText());

        var mover = Assert.Single(root.GetProperty("movers").EnumerateArray());
        Assert.Equal(KeyFor("Cyclonic Rift"), mover.GetProperty("positionKey").GetString());
        Assert.Equal("Cyclonic Rift", mover.GetProperty("name").GetString());
        Assert.Equal("30.00", mover.GetProperty("currentValueUsd").GetString());
        Assert.Equal("$30.00", mover.GetProperty("currentValueUsdDisplay").GetString());
        Assert.Equal("20.00", mover.GetProperty("deltaValueUsd").GetString());
        Assert.Equal("+$20.00", mover.GetProperty("deltaValueUsdDisplay").GetString());
        Assert.Equal(Iso(yesterday), mover.GetProperty("previousSnapshotDate").GetString());
        Assert.Equal(UsDate(yesterday), mover.GetProperty("previousSnapshotDateDisplay").GetString());

        var loser = Assert.Single(root.GetProperty("losers").EnumerateArray());
        Assert.Equal("Arcane Signet", loser.GetProperty("name").GetString());
        Assert.Equal("-5.00", loser.GetProperty("deltaValueUsd").GetString());
        Assert.Equal("-$5.00", loser.GetProperty("deltaValueUsdDisplay").GetString());

        Assert.Equal(
            [
                ("Cyclonic Rift", "30.00", "0.8571428571428571428571428571", "85.7%"),
                ("Arcane Signet", "5.00", "0.1428571428571428571428571429", "14.3%")
            ],
            Concentration(root));

        Assert.Equal(
            "analytics_page|35.00",
            await fixture.ScalarAdminAsync<string>(
                $"SELECT capture_source || '|' || total_value_usd::text FROM public.collection_value_snapshots WHERE user_id = '{owner}' AND snapshot_date = '{Iso(host.Today)}'",
                Cancellation));

        var loaded = Assert.Single(host.DashboardEvents());
        Assert.Equal(2030, loaded.EventId.Id);
        Assert.Equal("captured", loaded.Properties["snapshotStatus"]);
        Assert.Equal(2, loaded.Properties["historyLength"]);
        Assert.DoesNotContain(owner.ToString(), loaded.SearchableText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Cyclonic", loaded.SearchableText, StringComparison.Ordinal);
    }

    /// <summary>
    /// An <c>en-GB</c> owner sees dates and currency in <c>en-GB</c>, and shares in the
    /// locale-independent percent display: 1.00 of 8.00 is <c>12.5%</c>.
    /// </summary>
    [Fact]
    public async Task AnEnGbOwnerSeesLocalizedDatesAndCurrencyAndTheSameShareDisplay()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-locale@example.test", preferredLocale: "en-GB");
        await host.SeedAsync(owner, host.Today, [Priced("Seven", "7.00"), Priced("One", "1.00")]);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        var latest = root.GetProperty("latestSnapshot");
        Assert.Equal(host.Today.ToString("d MMM yyyy", CultureInfo.InvariantCulture), latest.GetProperty("snapshotDateDisplay").GetString());
        Assert.Equal("US$8.00", latest.GetProperty("totalValueUsdDisplay").GetString());
        Assert.Equal(
            [("Seven", "7.00", "0.875", "87.5%"), ("One", "1.00", "0.125", "12.5%")],
            Concentration(root));
        Assert.Equal(
            "US$1.00",
            root.GetProperty("concentration")[1].GetProperty("estimatedValueUsdDisplay").GetString());
    }

    /// <summary>
    /// Movement compares the latest snapshot with the newest one dated before it: a rise of
    /// 4.00 and a new position at 3.00 are movers, a position whose prior was unpriced moves
    /// by its whole value, a fall is a loser, and a vanished or unpriced position appears in
    /// neither list.
    /// </summary>
    [Fact]
    public async Task MovementComparesAgainstTheNewestPriorSnapshot()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-movement@example.test");
        var today = host.Today;
        await host.SeedAsync(owner, today.AddDays(-3), [Priced("Rising", "1.00"), Priced("Falling", "100.00")]);
        await host.SeedAsync(
            owner,
            today.AddDays(-1),
            [Priced("Rising", "10.00"), Priced("Vanished", "6.00"), Priced("Falling", "8.00"), MissingPrice("Was Unpriced")]);
        await host.SeedAsync(
            owner,
            today,
            [Priced("Rising", "14.00"), Priced("New One", "3.00"), Priced("Falling", "2.00"), Priced("Was Unpriced", "1.50"), MissingPrice("Unpriced")]);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal("present", root.GetProperty("snapshotStatus").GetString());
        Assert.Empty(host.Capture.Calls);
        Assert.Equal(
            [("Rising", "4.00", "+$4.00"), ("New One", "3.00", "+$3.00"), ("Was Unpriced", "1.50", "+$1.50")],
            Movement(root, "movers"));
        Assert.Equal([("Falling", "-6.00", "-$6.00")], Movement(root, "losers"));
        Assert.All(
            root.GetProperty("movers").EnumerateArray().Concat(root.GetProperty("losers").EnumerateArray()),
            row => Assert.Equal(Iso(today.AddDays(-1)), row.GetProperty("previousSnapshotDate").GetString()));
        Assert.DoesNotContain("Vanished", body.RootElement.GetProperty("movers").GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Vanished", body.RootElement.GetProperty("losers").GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("\"Unpriced\"", body.RootElement.GetProperty("concentration").GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>With one snapshot, movers and losers are empty and the window is not ready.</summary>
    [Fact]
    public async Task ASingleSnapshotHasNoComparisonWindow()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-single@example.test");
        await host.SeedAsync(owner, host.Today, [Priced("Arcane Signet", "8.00", 2)]);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal("present", root.GetProperty("snapshotStatus").GetString());
        Assert.False(root.GetProperty("comparisonWindowReady").GetBoolean());
        Assert.Empty(root.GetProperty("movers").EnumerateArray());
        Assert.Empty(root.GetProperty("losers").EnumerateArray());
        Assert.Equal([("Arcane Signet", "8.00", "1", "100.0%")], Concentration(root));
        Assert.Single(root.GetProperty("history").EnumerateArray());
    }

    /// <summary>
    /// A day whose collection holds only unpriced groups stays in the history at zero, and
    /// ranks nothing: no movers, losers, or concentration, because nothing in the latest
    /// snapshot is priced and its total is not positive.
    /// </summary>
    [Fact]
    public async Task AZeroValueDayStaysInTheHistoryAndRanksNothing()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-zero@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Counterspell", "10.00", 2), MissingPrice("Pikachu")]);
        host.Capture.Positions = [MissingPrice("Pikachu")];

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal("captured", root.GetProperty("snapshotStatus").GetString());
        Assert.Equal(
            ["10.00", "0"],
            root.GetProperty("history").EnumerateArray().Select(static snapshot => snapshot.GetProperty("totalValueUsd").GetString()));
        var latest = root.GetProperty("latestSnapshot");
        Assert.Equal("$0.00", latest.GetProperty("totalValueUsdDisplay").GetString());
        Assert.Equal(1, latest.GetProperty("missingPriceGroups").GetInt32());
        Assert.Equal(0, latest.GetProperty("pricedGroups").GetInt32());
        Assert.True(root.GetProperty("comparisonWindowReady").GetBoolean());
        Assert.Empty(root.GetProperty("movers").EnumerateArray());
        Assert.Empty(root.GetProperty("losers").EnumerateArray());
        Assert.Empty(root.GetProperty("concentration").EnumerateArray());
    }

    /// <summary>The history is the 30 newest snapshots, oldest first, today's last.</summary>
    [Fact]
    public async Task TheHistoryIsTheThirtyNewestSnapshotsInChronologicalOrder()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-history@example.test");
        for (var daysAgo = 31; daysAgo >= 0; daysAgo--)
        {
            await host.SeedAsync(owner, host.Today.AddDays(-daysAgo), [Priced("Card", (daysAgo + 1).ToString("0.00", CultureInfo.InvariantCulture))]);
        }

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal(
            Enumerable.Range(0, 30).Select(index => Iso(host.Today.AddDays(index - 29))),
            Dates(root.GetProperty("history")));
        var loser = Assert.Single(root.GetProperty("losers").EnumerateArray());
        Assert.Equal("-1.00", loser.GetProperty("deltaValueUsd").GetString());
        Assert.Empty(root.GetProperty("movers").EnumerateArray());
    }

    /// <summary>
    /// Members are camelCase and exactly the documented ones, every decimal is a JSON string
    /// with its stored scale, and positions carry no copy, print, or note member.
    /// </summary>
    [Fact]
    public async Task TheResponseCarriesDecimalsAsStringsAndOnlyTheDocumentedMembers()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-shape@example.test");
        await DashboardSeed.PricingRefreshAsync(fixture, host.Clock.NowSeconds.AddHours(-1), Cancellation);
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Rising", "1.5000")]);
        host.Capture.Positions =
        [
            Priced("Rising", "4.9500", 3) with { Notes = "private note", SetCode = "lea", CollectorNumber = "161", Finish = "foil", Condition = "played" },
            Priced("Falling", "0.25")
        ];
        await host.SeedAsync(owner, host.Today.AddDays(-2), [Priced("Falling", "1.00")]);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        AssertMembers(
            root,
            "comparisonWindowReady", "concentration", "history", "latestSnapshot", "losers", "movers", "snapshotStatus", "valuation");
        AssertMembers(
            root.GetProperty("latestSnapshot"),
            "missingFinishGroups", "missingPriceGroups", "pricedGroups", "snapshotDate", "snapshotDateDisplay", "totalCopies",
            "totalValueUsd", "totalValueUsdDisplay", "uniqueCards");
        Assert.Equal("5.2000", root.GetProperty("latestSnapshot").GetProperty("totalValueUsd").GetString());

        Assert.Equal(
            [("Rising", "3.4500", "+$3.45"), ("Falling", "0.25", "+$0.25")],
            Movement(root, "movers"));
        var mover = root.GetProperty("movers")[0];
        AssertMembers(
            mover,
            "collectorNumber", "condition", "currentValueUsd", "currentValueUsdDisplay", "deltaValueUsd", "deltaValueUsdDisplay",
            "finish", "name", "positionKey", "previousSnapshotDate", "previousSnapshotDateDisplay", "setCode");
        Assert.Equal(
            ("lea", "161", "foil", "played", "4.9500", "3.4500"),
            (mover.GetProperty("setCode").GetString(), mover.GetProperty("collectorNumber").GetString(),
                mover.GetProperty("finish").GetString(), mover.GetProperty("condition").GetString(),
                mover.GetProperty("currentValueUsd").GetString(), mover.GetProperty("deltaValueUsd").GetString()));
        Assert.Equal("+$3.45", mover.GetProperty("deltaValueUsdDisplay").GetString());

        var concentration = root.GetProperty("concentration")[0];
        AssertMembers(
            concentration,
            "collectorNumber", "condition", "estimatedValueUsd", "estimatedValueUsdDisplay", "finish", "name", "positionKey",
            "setCode", "shareOfTotal", "shareOfTotalDisplay");
        Assert.Equal(JsonValueKind.String, concentration.GetProperty("shareOfTotal").ValueKind);
        Assert.Equal("0.9519230769230769230769230769", concentration.GetProperty("shareOfTotal").GetString());
        Assert.Equal("95.2%", concentration.GetProperty("shareOfTotalDisplay").GetString());

        var valuation = root.GetProperty("valuation");
        AssertMembers(valuation, "capturedAt", "isCurrentDay", "pricesChangedSinceCapture", "pricing", "snapshotDate");
        AssertMembers(valuation.GetProperty("pricing"), "refreshedAt", "refreshedAtDisplay", "status");

        foreach (var row in root.GetProperty("movers").EnumerateArray()
                     .Concat(root.GetProperty("losers").EnumerateArray())
                     .Concat(root.GetProperty("concentration").EnumerateArray()))
        {
            foreach (var member in row.EnumerateObject().Where(static member => member.Name.EndsWith("Usd", StringComparison.Ordinal) || member.Name == "shareOfTotal"))
            {
                Assert.Equal(JsonValueKind.String, member.Value.ValueKind);
            }
        }

        foreach (var snapshot in root.GetProperty("history").EnumerateArray())
        {
            Assert.Equal(JsonValueKind.String, snapshot.GetProperty("totalValueUsd").ValueKind);
        }

        Assert.DoesNotContain("private note", root.GetRawText(), StringComparison.Ordinal);
    }

    internal static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string UsDate(DateOnly date) => date.ToString("MMM d, yyyy", CultureInfo.InvariantCulture);

    internal static string[] Dates(JsonElement history) =>
        [.. history.EnumerateArray().Select(static snapshot => snapshot.GetProperty("snapshotDate").GetString()!)];

    private static (string Name, string Value, string Share, string Display)[] Concentration(JsonElement root) =>
    [
        .. root.GetProperty("concentration").EnumerateArray().Select(static row => (
            row.GetProperty("name").GetString()!,
            row.GetProperty("estimatedValueUsd").GetString()!,
            row.GetProperty("shareOfTotal").GetString()!,
            row.GetProperty("shareOfTotalDisplay").GetString()!))
    ];

    private static (string Name, string Delta, string Display)[] Movement(JsonElement root, string list) =>
    [
        .. root.GetProperty(list).EnumerateArray().Select(static row => (
            row.GetProperty("name").GetString()!,
            row.GetProperty("deltaValueUsd").GetString()!,
            row.GetProperty("deltaValueUsdDisplay").GetString()!))
    ];

    private static void AssertMembers(JsonElement element, params string[] expected) =>
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            element.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
}
