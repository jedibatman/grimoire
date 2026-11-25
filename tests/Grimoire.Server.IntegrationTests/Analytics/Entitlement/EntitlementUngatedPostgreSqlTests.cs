using System.Net;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Entitlement;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>
/// "Analytics shape not current": product access and <c>grant-analytics</c> touch only
/// users, so they answer while analytics is absent or incompatible. The database is put in
/// each state (no <c>analytics</c> shape row, or one naming an unknown manifest version).
/// Over HTTP the host resolves a counting stub gate, which the routes never consult; the
/// command runs on the application's own gate, which reports the closed state.
/// </summary>
[Collection(AnalyticsEntitlementPostgreSqlTestGroup.Name)]
public sealed class EntitlementUngatedPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Json = EntitlementHost.Json;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(nameof(AnalyticsState.Absent))]
    [InlineData(nameof(AnalyticsState.Incompatible))]
    public async Task ProductAccessAnswersWhileAnalyticsIsUnavailable(string state)
    {
        var analytics = new ClosedAnalyticsStateProbe(Enum.Parse<AnalyticsState>(state));
        await using var host = await EntitlementHost.StartAsync(fixture, analytics);
        Assert.Same(analytics, host.Factory.Services.GetRequiredService<IAnalyticsStateProbe>());
        var (administrator, _) = await host.SignInAsync("ungated.admin@example.test", administrator: true);
        var (member, memberId) = await host.SignInAsync("ungated.member@example.test");

        using (var lookup = await EntitlementHost.LookupAsync(administrator, EntitlementHost.LookupBody("ungated.member@example.test")))
        using (var found = await EntitlementHost.ReadJsonAsync(lookup, HttpStatusCode.OK, Json))
        {
            Assert.Equal(memberId, found.RootElement.GetProperty("userId").GetGuid());
        }

        using (var update = await EntitlementHost.UpdateAsync(administrator, memberId, ProductTiers.Premium, administrator: false))
        using (var updated = await EntitlementHost.ReadJsonAsync(update, HttpStatusCode.OK, Json))
        {
            Assert.Equal("premium", updated.RootElement.GetProperty("productTier").GetString());
        }

        Assert.Equal("premium", await host.ScalarAsync<string>($"SELECT product_tier FROM public.users WHERE id = '{memberId}'"));
        Assert.Equal(HttpStatusCode.OK, await EntitlementHost.ProbeAsync(member));
        Assert.Equal(0, analytics.Calls);
    }

    [Theory]
    [InlineData(nameof(AnalyticsState.Absent))]
    [InlineData(nameof(AnalyticsState.Incompatible))]
    public async Task GrantAnalyticsRunsWhileAnalyticsIsUnavailable(string state)
    {
        var analytics = new ClosedAnalyticsStateProbe(Enum.Parse<AnalyticsState>(state));
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await analytics.ApplyAsync(fixture, Cancellation);
        var userId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "ungated.grant@example.test", Cancellation);

        Assert.Equal(0, await RunGrantAsync(analytics.State, "ungated.grant@example.test"));
        Assert.Equal("premium", await fixture.ScalarAdminAsync<string>($"SELECT product_tier FROM public.users WHERE id = '{userId}'", Cancellation));
        Assert.Equal(0, await RunGrantAsync(analytics.State, "ungated.grant@example.test"));
        Assert.Equal(GrantAnalyticsCommand.UserNotFoundExitCode, await RunGrantAsync(analytics.State, "nobody@example.test"));
    }

    /// <summary>
    /// The guard, then the command, in the grant-analytics mode. The application's own
    /// analytics gate is asked first, to show it reports the closed state.
    /// </summary>
    private async Task<int> RunGrantAsync(AnalyticsState state, string email)
    {
        await using var services = ServerServices.Create(RuntimeMode.GrantAnalytics, fixture.ServerSettings());
        await services.GetRequiredService<OneShotGuard>().RunAsync(Cancellation);
        Assert.Equal(state, (await services.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(Cancellation)).State);
        return await services.GetRequiredService<GrantAnalyticsCommand>().RunAsync(email, Cancellation);
    }
}
