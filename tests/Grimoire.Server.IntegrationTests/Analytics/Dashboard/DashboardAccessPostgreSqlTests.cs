using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Analytics.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.DashboardContractPostgreSqlTests;
using static Grimoire.Server.IntegrationTests.Analytics.Dashboards.SeedPosition;

namespace Grimoire.Server.IntegrationTests.Analytics.Dashboards;

/// <summary>
/// Who may load the dashboard and whose rows it shows: the policy matrix, request
/// protection, owner scoping against another owner's history and against an owner named in
/// the request, and the analytics-unavailable answers for a closed gate and a failed load
/// capture.
/// </summary>
[Collection(AnalyticsDashboardPostgreSqlTestGroup.Name)]
public sealed class DashboardAccessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string SentinelName = "Foreign Sentinel Card";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Another premium owner with a longer, richer history (and today's snapshot) does not
    /// leak into the caller's dashboard; the caller's own missing snapshot is still captured,
    /// and the other owner's rows do not change.
    /// </summary>
    [Fact]
    public async Task TheDashboardHoldsOnlyTheCallersRows()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-owner@example.test");
        var other = await host.CreateUserAsync("dashboard-other@example.test");
        await host.SetAccessAsync(other, ProductTiers.Premium);
        for (var daysAgo = 4; daysAgo >= 0; daysAgo--)
        {
            await host.SeedAsync(other, host.Today.AddDays(-daysAgo), [Priced(SentinelName, $"{900 + daysAgo}.00"), Priced("Shared Name", "50.00")]);
        }

        await host.SeedAsync(owner, host.Today.AddDays(-2), [Priced("Shared Name", "1.00")]);
        host.Capture.Positions = [Priced("Shared Name", "2.00")];
        var foreignBefore = await DashboardSeed.OwnerDigestAsync(fixture, other, Cancellation);

        using var body = await DashboardHost.LoadJsonAsync(browser);
        var root = body.RootElement;

        Assert.Equal("captured", root.GetProperty("snapshotStatus").GetString());
        Assert.Equal([Iso(host.Today.AddDays(-2)), Iso(host.Today)], Dates(root.GetProperty("history")));
        Assert.Equal(["1.00", "2.00"], root.GetProperty("history").EnumerateArray().Select(static row => row.GetProperty("totalValueUsd").GetString()));
        var mover = Assert.Single(root.GetProperty("movers").EnumerateArray());
        Assert.Equal("1.00", mover.GetProperty("deltaValueUsd").GetString());
        Assert.Equal(Iso(host.Today.AddDays(-2)), mover.GetProperty("previousSnapshotDate").GetString());
        Assert.Equal("1", Assert.Single(root.GetProperty("concentration").EnumerateArray()).GetProperty("shareOfTotal").GetString());
        Assert.DoesNotContain(SentinelName, root.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("50.00", root.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(other.ToString(), root.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.All(host.Capture.Calls, call => Assert.Equal(owner, call.Owner));
        Assert.Equal(foreignBefore, await DashboardSeed.OwnerDigestAsync(fixture, other, Cancellation));
    }

    /// <summary>
    /// An owner named in the body, the query, or a header changes nothing: the answer is the
    /// caller's own dashboard, and every capture is the caller's.
    /// </summary>
    [Fact]
    public async Task AnOwnerNamedInTheRequestIsIgnored()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-caller@example.test");
        var other = await host.CreateUserAsync("dashboard-named@example.test");
        await host.SetAccessAsync(other, ProductTiers.Premium);
        await host.SeedAsync(other, host.Today.AddDays(-1), [Priced(SentinelName, "999.00")]);
        await host.SeedAsync(owner, host.Today, [Priced("Own Card", "4.00")]);

        string expected;
        using (var plain = await DashboardHost.LoadJsonAsync(browser))
        {
            expected = plain.RootElement.GetRawText();
        }

        var named = JsonSerializer.Serialize(new { userId = other, ownerId = other, user_id = other });
        string[] attempts =
        [
            await LoadTextAsync(browser, named, DashboardHost.Path),
            await LoadTextAsync(browser, null, $"{DashboardHost.Path}?userId={other:D}&ownerId={other:D}"),
            await LoadTextAsync(browser, named, $"{DashboardHost.Path}?user_id={other:D}", header: other)
        ];

        Assert.All(attempts, attempt => Assert.Equal(expected, attempt));
        Assert.Empty(host.Capture.Calls);
        Assert.Equal(1, await DashboardSeed.SnapshotCountAsync(fixture, other, Cancellation));
    }

    /// <summary>
    /// Anonymous and bearer callers get <c>401</c>; free-tier callers, administrators
    /// included, get <c>403</c> with nothing captured or written; premium callers load,
    /// whatever their administrator status.
    /// </summary>
    [Fact]
    public async Task ThePolicyMatrixDecidesBeforeTheLoad()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (free, freeId) = await host.SignInAsync("dashboard-free@example.test", ProductTiers.Free);
        var (freeAdministrator, freeAdministratorId) = await host.SignInAsync("dashboard-free-admin@example.test", ProductTiers.Free, administrator: true);
        var (premium, _) = await host.SignInAsync("dashboard-premium@example.test");
        var (premiumAdministrator, premiumAdministratorId) = await host.SignInAsync("dashboard-premium-admin@example.test", administrator: true);

        var before = await host.DigestAsync();

        var anonymous = new AccountBrowser(host.Client);
        await anonymous.FetchAntiforgeryAsync(Cancellation);
        using (var response = await DashboardHost.LoadAsync(anonymous))
        {
            Assert.Equal("urn:grimoire:problem:unauthenticated", await DashboardHost.ReadProblemTypeAsync(response, HttpStatusCode.Unauthorized));
        }

        var token = await host.BearerTokenAsync(premiumAdministratorId);
        using (var request = new HttpRequestMessage(HttpMethod.Post, DashboardHost.Path))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await host.Client.SendAsync(request, Cancellation);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        foreach (var browser in new[] { free, freeAdministrator })
        {
            using var response = await DashboardHost.LoadAsync(browser);
            Assert.Equal("urn:grimoire:problem:forbidden", await DashboardHost.ReadProblemTypeAsync(response, HttpStatusCode.Forbidden));
        }

        Assert.Empty(host.Capture.Calls);
        Assert.Equal(before, await host.DigestAsync());
        Assert.Equal(0, await DashboardSeed.SnapshotCountAsync(fixture, freeId, Cancellation));
        Assert.Equal(0, await DashboardSeed.SnapshotCountAsync(fixture, freeAdministratorId, Cancellation));

        foreach (var browser in new[] { premium, premiumAdministrator })
        {
            using var body = await DashboardHost.LoadJsonAsync(browser);
            Assert.Equal("captured", body.RootElement.GetProperty("snapshotStatus").GetString());
        }

        Assert.Equal(2, host.Capture.Calls.Count);
        Assert.DoesNotContain(host.DashboardEvents(), static entry => entry.EventId.Id == 2031);
    }

    /// <summary>A tier change applies on the caller's next request, both ways.</summary>
    [Fact]
    public async Task ATierChangeAppliesOnTheNextRequest()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, userId) = await host.SignInAsync("dashboard-tier@example.test", ProductTiers.Free);

        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(browser));
        await host.SetAccessAsync(userId, ProductTiers.Premium);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(browser));
        await host.SetAccessAsync(userId, ProductTiers.Free);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(browser));
    }

    /// <summary>
    /// The expected-user check (<c>409</c>) and antiforgery (<c>400</c>) run before the
    /// handler, so neither request captures or writes.
    /// </summary>
    [Fact]
    public async Task RequestProtectionRunsBeforeTheLoad()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-protection@example.test");

        using (var response = await DashboardHost.LoadAsync(browser, expectedUser: false))
        {
            Assert.Equal("urn:grimoire:problem:principal-changed", await DashboardHost.ReadProblemTypeAsync(response, HttpStatusCode.Conflict));
        }

        using (var response = await DashboardHost.LoadAsync(browser, antiforgery: false))
        {
            Assert.Equal("urn:grimoire:problem:antiforgery", await DashboardHost.ReadProblemTypeAsync(response, HttpStatusCode.BadRequest));
        }

        Assert.Empty(host.Capture.Calls);
        Assert.Equal(0, await DashboardSeed.SnapshotCountAsync(fixture, owner, Cancellation));
    }

    /// <summary>
    /// While the analytics gate is closed the route answers <c>503</c> with its state, reads
    /// and captures nothing, and logs the failure stage; product access is not involved.
    /// </summary>
    [Theory]
    [InlineData(null, "absent")]
    [InlineData("v999", "incompatible")]
    public async Task AClosedGateAnswersUnavailableWithItsState(string? version, string state)
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-gate@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Card", "1.00")]);
        var before = await host.DigestAsync();
        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, version, Cancellation);

        using var response = await DashboardHost.LoadAsync(browser);

        Assert.Equal(state, await DashboardHost.ReadUnavailableStateAsync(response));
        Assert.Empty(host.Capture.Calls);
        Assert.Equal(before, await host.DigestAsync());
        var failed = Assert.Single(host.DashboardEvents());
        Assert.Equal(2031, failed.EventId.Id);
        Assert.Equal(state, failed.Properties["stage"]);

        await AnalyticsPersistenceTestSupport.SetAnalyticsRowAsync(fixture, AnalyticsShape.ManifestVersion, Cancellation);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(browser));
    }

    /// <summary>
    /// A failed load capture answers <c>503</c>: <c>collection-unavailable</c> when the
    /// collection reader was unavailable, the gate's own state when the capture found it
    /// closed, and <c>capture-failed</c> for any other stage. No snapshot row changes.
    /// </summary>
    [Theory]
    [InlineData("failed", AnalyticsCaptureStages.CollectionUnavailable, "collection-unavailable")]
    [InlineData("failed", AnalyticsCaptureStages.Write, "capture-failed")]
    [InlineData("failed", AnalyticsCaptureStages.Lock, "capture-failed")]
    [InlineData("failed", AnalyticsCaptureStages.Read, "capture-failed")]
    [InlineData("failed", AnalyticsCaptureStages.Cancelled, "capture-failed")]
    [InlineData("unavailable", "absent", "absent")]
    [InlineData("unavailable", "incompatible", "incompatible")]
    public async Task AFailedLoadCaptureAnswersUnavailableWithItsState(string status, string detail, string state)
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-capture-failure@example.test");
        await host.SeedAsync(owner, host.Today.AddDays(-1), [Priced("Card", "1.00")]);
        host.Capture.Answer = status == "failed"
            ? DashboardCaptureDouble.Failed(detail, host.Today)
            : DashboardCaptureDouble.Unavailable(detail == "absent" ? AnalyticsState.Absent : AnalyticsState.Incompatible, host.Today);
        var before = await host.DigestAsync();

        using var response = await DashboardHost.LoadAsync(browser);

        Assert.Equal(state, await DashboardHost.ReadUnavailableStateAsync(response));
        Assert.Equal([(owner, AnalyticsCaptureSources.AnalyticsPage, false)], host.Capture.Calls);
        Assert.Equal(before, await host.DigestAsync());
        var failed = Assert.Single(host.DashboardEvents());
        Assert.Equal(2031, failed.EventId.Id);
        Assert.Equal(state, failed.Properties["stage"]);
        Assert.DoesNotContain(owner.ToString(), failed.SearchableText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A read that fails after the gate opened answers the platform's redacted <c>500</c> and
    /// logs the load-failed event with stage <c>read</c>, carrying no owner or row data.
    /// </summary>
    [Fact]
    public async Task AFailedReadAnswersTheServerErrorAndLogsTheReadStage()
    {
        await using var host = await DashboardHost.StartAsync(fixture);
        var (browser, owner) = await host.SignInAsync("dashboard-read-failure@example.test");
        await host.SeedAsync(owner, host.Today, [Priced(SentinelName, "1.00")]);
        await fixture.ExecuteAdminAsync(
            $"REVOKE SELECT ON public.collection_value_snapshot_positions FROM {PostgreSqlFixture.WebRole}",
            Cancellation);

        using (var response = await DashboardHost.LoadAsync(browser))
        {
            Assert.Equal(
                "https://www.rfc-editor.org/rfc/rfc9110#section-15.6.1",
                await DashboardHost.ReadProblemTypeAsync(response, HttpStatusCode.InternalServerError));
        }

        Assert.Empty(host.Capture.Calls);
        var failed = Assert.Single(host.DashboardEvents());
        Assert.Equal(2031, failed.EventId.Id);
        Assert.Equal("read", failed.Properties["stage"]);
        Assert.DoesNotContain(owner.ToString(), failed.SearchableText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(SentinelName, failed.SearchableText, StringComparison.Ordinal);

        await fixture.ExecuteAdminAsync(
            $"GRANT SELECT ON public.collection_value_snapshot_positions TO {PostgreSqlFixture.WebRole}",
            Cancellation);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(browser));
    }

    private static async Task<HttpStatusCode> StatusAsync(AccountBrowser browser)
    {
        using var response = await DashboardHost.LoadAsync(browser);
        return response.StatusCode;
    }

    private static async Task<string> LoadTextAsync(AccountBrowser browser, string? body, string path, Guid? header = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, DashboardHost.Json);
        }

        request.Headers.Add("X-XSRF-TOKEN", browser.AntiforgeryToken!);
        request.Headers.Add("X-Grimoire-Expected-User", browser.ExpectedUser!.Value.ToString("D"));
        if (header is { } named)
        {
            request.Headers.Add("X-Grimoire-User", named.ToString("D"));
            request.Headers.Add("X-User-Id", named.ToString("D"));
        }

        using var response = await browser.SendAsync(request, Cancellation);
        using var document = await DashboardHost.ReadJsonAsync(response, HttpStatusCode.OK, DashboardHost.Json);
        return document.RootElement.GetRawText();
    }
}
