using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.IntegrationTests.Analytics.Capture;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.SeedPosition;

namespace Grimoire.Server.IntegrationTests.Analytics.Dashboards;

/// <summary>
/// The dashboard load through the application's own capture service rather than the double:
/// the first load of the day writes today's snapshot with the page as its source, and the
/// next load finds it and writes nothing.
/// </summary>
[Collection(AnalyticsDashboardPostgreSqlTestGroup.Name)]
public sealed class DashboardRealCapturePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheFirstLoadOfTheDayCapturesThroughTheRealServiceAndTheNextFindsIt()
    {
        await using var host = await DashboardHost.StartAsync(fixture, realCapture: true);
        var (browser, owner) = await host.SignInAsync("dashboard-real-capture@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Card", "1.00")]);

        using (var first = await DashboardHost.LoadJsonAsync(browser))
        {
            Assert.Equal("captured", first.RootElement.GetProperty("snapshotStatus").GetString());
            Assert.Equal(
                [DashboardContractPostgreSqlTests.Iso(host.Today.AddDays(-1)), DashboardContractPostgreSqlTests.Iso(host.Today)],
                DashboardContractPostgreSqlTests.Dates(first.RootElement.GetProperty("history")));
            Assert.Equal("0", first.RootElement.GetProperty("latestSnapshot").GetProperty("totalValueUsd").GetString());
        }

        var stored = Assert.IsType<StoredSnapshot>(await AnalyticsCaptureRows.SnapshotAsync(fixture, owner, host.Today, Cancellation));
        Assert.Equal(AnalyticsCaptureSources.AnalyticsPage, stored.CaptureSource);
        Assert.Equal((0m, 0, 0), (stored.TotalValueUsd, stored.TotalCopies, stored.UniqueCards));
        Assert.Empty(await AnalyticsCaptureRows.PositionsAsync(fixture, owner, host.Today, Cancellation));
        Assert.Empty(host.Capture.Calls);

        var after = await host.DigestAsync();
        using (var second = await DashboardHost.LoadJsonAsync(browser))
        {
            Assert.Equal("present", second.RootElement.GetProperty("snapshotStatus").GetString());
        }

        Assert.Equal(after, await host.DigestAsync());
        Assert.Equal(2, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
        Assert.Empty(await AnalyticsCaptureRows.RetryJobsAsync(fixture, Cancellation));
    }
}
