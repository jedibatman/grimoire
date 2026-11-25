using System.Net;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>
/// The session status's <c>hasAnalyticsCapability</c> against the real web host on
/// PostgreSQL 16: always present, false when anonymous, and read from the persisted tier on
/// every request by the same rule as the analytics capability policy, independent of
/// administrator status.
/// </summary>
[Collection(AnalyticsEntitlementPostgreSqlTestGroup.Name)]
public sealed class SessionCapabilityFlagPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SessionStatusFollowsThePersistedTierOnEveryRequest()
    {
        await using var host = await EntitlementHost.StartAsync(fixture);
        var browser = new AccountBrowser(host.Client);

        using (var anonymous = await browser.SessionAsync(Cancellation))
        {
            Assert.False(anonymous.RootElement.GetProperty("authenticated").GetBoolean());
            Assert.False(anonymous.RootElement.GetProperty("hasAnalyticsCapability").GetBoolean());
        }

        var userId = await browser.SignInAsync(host.Mailer, "session.capability@example.test", Cancellation);
        await AssertFlagsAsync(browser, isAdministrator: false, hasCapability: false);

        // Each change is seen on the next request, without a new sign-in, and the flag always
        // agrees with the capability policy.
        foreach (var (tier, administrator) in new[]
                 {
                     (ProductTiers.Premium, false),
                     (ProductTiers.Free, true),
                     (ProductTiers.Premium, true),
                     (ProductTiers.Free, false)
                 })
        {
            await host.ExecuteAsync(
                $"UPDATE public.users SET product_tier = '{tier}', is_admin = {(administrator ? "true" : "false")} WHERE id = '{userId}'");
            var hasCapability = tier == ProductTiers.Premium;
            await AssertFlagsAsync(browser, administrator, hasCapability);
            Assert.Equal(
                hasCapability ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
                await EntitlementHost.ProbeAsync(browser));
        }
    }

    private static async Task AssertFlagsAsync(AccountBrowser browser, bool isAdministrator, bool hasCapability)
    {
        using var session = await browser.SessionAsync(Cancellation);
        Assert.True(session.RootElement.GetProperty("authenticated").GetBoolean());
        Assert.Equal(isAdministrator, session.RootElement.GetProperty("isAdministrator").GetBoolean());
        Assert.Equal(hasCapability, session.RootElement.GetProperty("hasAnalyticsCapability").GetBoolean());
    }
}
