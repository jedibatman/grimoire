using Grimoire.Server.Features.Analytics.Internal.Dashboard;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.DashboardContractPostgreSqlTests;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.SeedPosition;

namespace Grimoire.Server.IntegrationTests.Analytics.Dashboards;

/// <summary>
/// The load's own snapshot status (<c>captured</c>, <c>deduplicated</c>, or <c>present</c>,
/// with nothing written when present) and the valuation freshness, computed at read time
/// from the persisted snapshot and pricing rows without capturing again.
/// </summary>
[Collection(AnalyticsDashboardPostgreSqlTestGroup.Name)]
public sealed class DashboardSnapshotStatusAndFreshnessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>With today's snapshot present, no row changes, nothing is captured, and the status is <c>present</c>.</summary>
    [Fact]
    public async Task ALoadWithTodaysSnapshotWritesNothingAndReportsPresent()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-present@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Card", "1.00")]);
        await host.SeedAsync(owner, host.Today, [Priced("Card", "2.00")]);
        var before = await host.DigestAsync();

        using var body = await DashboardHost.LoadJsonAsync(browser);

        Assert.Equal("present", body.RootElement.GetProperty("snapshotStatus").GetString());
        Assert.Empty(host.Capture.Calls);
        Assert.Equal(before, await host.DigestAsync());
        var loaded = Assert.Single(host.DashboardEvents());
        Assert.Equal("present", loaded.Properties["snapshotStatus"]);
        Assert.Equal(2, loaded.Properties["historyLength"]);
    }

    /// <summary>
    /// A first-ever load captures and reports <c>captured</c>, even for an empty collection;
    /// the next load finds today's snapshot and reports <c>present</c> without capturing again.
    /// </summary>
    [Fact]
    public async Task TheCapturingLoadReportsCapturedAndTheNextLoadPresent()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-first@example.test");

        using (var first = await DashboardHost.LoadJsonAsync(browser))
        {
            Assert.Equal("captured", first.RootElement.GetProperty("snapshotStatus").GetString());
            Assert.Equal([Iso(host.Today)], Dates(first.RootElement.GetProperty("history")));
            Assert.Equal("0", first.RootElement.GetProperty("latestSnapshot").GetProperty("totalValueUsd").GetString());
            Assert.False(first.RootElement.GetProperty("comparisonWindowReady").GetBoolean());
        }

        var after = await host.DigestAsync();
        using (var second = await DashboardHost.LoadJsonAsync(browser))
        {
            Assert.Equal("present", second.RootElement.GetProperty("snapshotStatus").GetString());
        }

        Assert.Single(host.Capture.Calls);
        Assert.Equal(after, await host.DigestAsync());
        Assert.Equal(1, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
    }

    /// <summary>
    /// When another capture inserts today's header between the load's check and its own
    /// capture, the load's capture refreshes that header and the load reports
    /// <c>deduplicated</c>.
    /// </summary>
    [Fact]
    public async Task ACaptureThatRefreshesAnExistingHeaderReportsDeduplicated()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-deduplicated@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Card", "1.00")]);
        host.Capture.Positions = [Priced("Card", "3.00")];
        host.Capture.RefreshExisting = true;

        using var body = await DashboardHost.LoadJsonAsync(browser);

        Assert.Equal("deduplicated", body.RootElement.GetProperty("snapshotStatus").GetString());
        Assert.Equal([Iso(host.Today.AddDays(-1)), Iso(host.Today)], Dates(body.RootElement.GetProperty("history")));
        Assert.Equal(2, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
        Assert.Equal("deduplicated", Assert.Single(host.DashboardEvents()).Properties["snapshotStatus"]);
    }

    /// <summary>
    /// Today's snapshot was captured three hours ago and a pricing refresh completed an hour
    /// ago: prices changed since capture, pricing is fresh with its refresh time, and no
    /// snapshot row changes.
    /// </summary>
    [Fact]
    public async Task APricingRefreshAfterTheCaptureIsReportedWithoutCapturing()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-refreshed@example.test");
        var capturedAt = host.Clock.NowSeconds.AddHours(-3);
        var refreshedAt = host.Clock.NowSeconds.AddHours(-1);
        await host.SeedAsync(owner, host.Today, [Priced("Card", "2.00")], capturedAt);
        await DashboardSeed.PricingRefreshAsync(fixture, refreshedAt, Cancellation);
        var before = await host.DigestAsync();

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var valuation = body.RootElement.GetProperty("valuation");

        Assert.True(valuation.GetProperty("pricesChangedSinceCapture").GetBoolean());
        Assert.Equal(capturedAt, valuation.GetProperty("capturedAt").GetDateTimeOffset());
        Assert.Equal(Iso(host.Today), valuation.GetProperty("snapshotDate").GetString());
        Assert.True(valuation.GetProperty("isCurrentDay").GetBoolean());
        var pricing = valuation.GetProperty("pricing");
        Assert.Equal(CatalogPricingFreshnessStatuses.Fresh, pricing.GetProperty("status").GetString());
        Assert.Equal(refreshedAt, pricing.GetProperty("refreshedAt").GetDateTimeOffset());
        Assert.Equal(
            DateTimeDisplayProductRule.Format(refreshedAt, DisplayLocales.EnglishUnitedStates),
            pricing.GetProperty("refreshedAtDisplay").GetString());
        Assert.Empty(host.Capture.Calls);
        Assert.Equal(before, await host.DigestAsync());
    }

    /// <summary>
    /// A refresh that completed before the capture, or at the same second, leaves prices
    /// unchanged since capture.
    /// </summary>
    [Theory]
    [InlineData(-4)]
    [InlineData(-3)]
    public async Task APricingRefreshAtOrBeforeTheCaptureIsNotReported(int refreshHoursAgo)
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-unchanged@example.test");
        // One clock read: a second boundary between two reads would put the "same second"
        // refresh one second after the capture.
        var now = host.Clock.NowSeconds;
        await host.SeedAsync(owner, host.Today, [Priced("Card", "2.00")], now.AddHours(-3));
        await DashboardSeed.PricingRefreshAsync(fixture, now.AddHours(refreshHoursAgo), Cancellation);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var valuation = body.RootElement.GetProperty("valuation");

        Assert.False(valuation.GetProperty("pricesChangedSinceCapture").GetBoolean());
        Assert.Equal(CatalogPricingFreshnessStatuses.Fresh, valuation.GetProperty("pricing").GetProperty("status").GetString());
    }

    /// <summary>With no completed pricing refresh, pricing is <c>missing</c> with no time, and prices are unchanged.</summary>
    [Fact]
    public async Task PricingWithoutACompletedRefreshIsMissing()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-missing-pricing@example.test");
        await host.SeedAsync(owner, host.Today, [MissingPrice("Binder Notes")]);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var valuation = body.RootElement.GetProperty("valuation");
        var pricing = valuation.GetProperty("pricing");

        Assert.Equal(CatalogPricingFreshnessStatuses.Missing, pricing.GetProperty("status").GetString());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, pricing.GetProperty("refreshedAt").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, pricing.GetProperty("refreshedAtDisplay").ValueKind);
        Assert.False(valuation.GetProperty("pricesChangedSinceCapture").GetBoolean());
    }

    /// <summary>
    /// A refresh older than the 24-hour window is <c>stale</c>; the load's own capture is the
    /// capture time, so prices are unchanged since it.
    /// </summary>
    [Fact]
    public async Task PricingRefreshedOverADayAgoIsStaleAndTheLoadCaptureIsTheCaptureTime()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, _) = await host.SignInAsync("dashboard-stale-pricing@example.test", preferredLocale: "en-GB");
        var refreshedAt = host.Clock.NowSeconds.AddHours(-30);
        await DashboardSeed.PricingRefreshAsync(fixture, refreshedAt, Cancellation);
        host.Capture.Positions = [Priced("Card", "2.00")];
        var before = host.Clock.NowSeconds;

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var valuation = body.RootElement.GetProperty("valuation");
        var pricing = valuation.GetProperty("pricing");

        Assert.Equal("captured", body.RootElement.GetProperty("snapshotStatus").GetString());
        Assert.Equal(CatalogPricingFreshnessStatuses.Stale, pricing.GetProperty("status").GetString());
        Assert.Equal(
            DateTimeDisplayProductRule.Format(refreshedAt, DisplayLocales.EnglishGreatBritain),
            pricing.GetProperty("refreshedAtDisplay").GetString());
        Assert.InRange(valuation.GetProperty("capturedAt").GetDateTimeOffset(), before, host.Clock.NowSeconds);
        Assert.False(valuation.GetProperty("pricesChangedSinceCapture").GetBoolean());
        Assert.True(valuation.GetProperty("isCurrentDay").GetBoolean());
    }

    /// <summary>
    /// A refresh skipped after the capture changed no price: it counts toward pricing
    /// freshness, which is <c>fresh</c> as of the skip, but prices are unchanged since the
    /// capture, which came after the latest completed refresh.
    /// </summary>
    [Fact]
    public async Task ARefreshSkippedAfterTheCaptureIsNotAPriceChange()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-skipped@example.test");
        var skippedAt = host.Clock.NowSeconds.AddHours(-1);
        await DashboardSeed.PricingRefreshAsync(fixture, host.Clock.NowSeconds.AddHours(-4), Cancellation);
        await host.SeedAsync(owner, host.Today, [Priced("Card", "2.00")], host.Clock.NowSeconds.AddHours(-3));
        await DashboardSeed.PricingRefreshAsync(fixture, skippedAt, Cancellation, status: "skipped");

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var valuation = body.RootElement.GetProperty("valuation");
        var pricing = valuation.GetProperty("pricing");

        Assert.Equal(CatalogPricingFreshnessStatuses.Fresh, pricing.GetProperty("status").GetString());
        Assert.Equal(skippedAt, pricing.GetProperty("refreshedAt").GetDateTimeOffset());
        Assert.False(valuation.GetProperty("pricesChangedSinceCapture").GetBoolean());

        await DashboardSeed.PricingRefreshAsync(fixture, host.Clock.NowSeconds.AddMinutes(-30), Cancellation);
        using var later = await DashboardHost.LoadJsonAsync(browser);
        Assert.True(later.RootElement.GetProperty("valuation").GetProperty("pricesChangedSinceCapture").GetBoolean());
    }

    /// <summary>
    /// The rule is "the latest snapshot is not dated the current UTC date", so a later-dated
    /// latest snapshot (as an import could bring) does not count as today's: each load
    /// captures the current date, and the valuation describes the later-dated latest snapshot
    /// as not the current day.
    /// </summary>
    [Fact]
    public async Task ALatestSnapshotDatedAfterTheCurrentDateStillCapturesTheCurrentDate()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-future@example.test");
        var tomorrow = host.Today.AddDays(1);
        await host.SeedAsync(owner, tomorrow, [Priced("Card", "5.00")]);
        host.Capture.Positions = [Priced("Card", "4.00")];

        using (var first = await DashboardHost.LoadJsonAsync(browser))
        {
            var root = first.RootElement;
            Assert.Equal("captured", root.GetProperty("snapshotStatus").GetString());
            Assert.Equal([Iso(host.Today), Iso(tomorrow)], Dates(root.GetProperty("history")));
            Assert.Equal(Iso(tomorrow), root.GetProperty("latestSnapshot").GetProperty("snapshotDate").GetString());
            var valuation = root.GetProperty("valuation");
            Assert.Equal(Iso(tomorrow), valuation.GetProperty("snapshotDate").GetString());
            Assert.False(valuation.GetProperty("isCurrentDay").GetBoolean());
            Assert.Equal("1.00", Assert.Single(root.GetProperty("movers").EnumerateArray()).GetProperty("deltaValueUsd").GetString());
        }

        using (var second = await DashboardHost.LoadJsonAsync(browser))
        {
            Assert.Equal("deduplicated", second.RootElement.GetProperty("snapshotStatus").GetString());
        }

        Assert.Equal(2, host.Capture.Calls.Count);
        Assert.Equal(2, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
    }

    /// <summary>
    /// A load capture that the caller's cancellation ends propagates the cancellation: no
    /// analytics-unavailable answer and no load-failed event.
    /// </summary>
    [Fact]
    public async Task ACaptureEndedByTheCallersCancellationPropagatesIt()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (_, owner) = await host.SignInAsync("dashboard-cancelled@example.test");
        host.Capture.WaitForCancellation = true;
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var dashboard = scope.ServiceProvider.GetRequiredService<AnalyticsDashboardService>();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);

        var load = dashboard.LoadAsync(owner, DisplayLocales.EnglishUnitedStates, cancellation.Token);
        await host.Capture.Entered.Task.WaitAsync(Cancellation);
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.Single(host.Capture.Calls);
        Assert.Empty(host.DashboardEvents());
        Assert.Equal(0, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
    }
}
