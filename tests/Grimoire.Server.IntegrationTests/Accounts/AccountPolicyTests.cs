using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The <c>InternalAdministrator</c> and <c>ProductCapability:analytics</c> policies
/// (design Decision 13) through the real composition root and session handler against
/// PostgreSQL 16. Test-only probe endpoints are attached by a startup filter in this
/// assembly, so the application assembly maps none of them; the probe sets its endpoint
/// before routing and then runs the real gate, authentication, and authorization.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AccountPolicyPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string AdministratorProbe = "/app-api/__policy/administrator";
    private const string AnalyticsProbe = "/app-api/__policy/analytics";
    private const string AuthenticatedProbe = "/app-api/__policy/authenticated";
    private const string ForbiddenType = "urn:grimoire:problem:forbidden";

    private readonly CapturingAccountMailer _mailer = new();

    /// <summary>
    /// A signed-in user without administrator status or the premium tier is denied with
    /// a <c>403</c> even when the browser presents headers and cookies asserting both.
    /// Granting access in the database applies to the same session on its next request,
    /// and revoking it denies again: the policies read the persisted user every request.
    /// </summary>
    [Fact]
    public async Task PoliciesReadTheAdministratorFlagAndTierFromThePersistedUser()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var anonymous = new AccountBrowser(host.Client);
        foreach (var probe in new[] { AdministratorProbe, AnalyticsProbe, AuthenticatedProbe })
        {
            using var response = await GetAsync(anonymous, probe, forged: true, cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var browser = new AccountBrowser(host.Client);
        var userId = await browser.SignInAsync(_mailer, "policy.reader@example.test", cancellationToken);

        using (var authenticated = await GetAsync(browser, AuthenticatedProbe, forged: false, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, authenticated.StatusCode);
            Assert.Equal(userId.ToString("D"), await authenticated.Content.ReadAsStringAsync(cancellationToken));
        }

        await AssertDeniedAsync(browser, cancellationToken);

        // Another administrator exists, so the reader can later be demoted again.
        await AccountAccessTestData.InsertUserAsync(
            fixture,
            Guid.NewGuid(),
            "standing.admin@example.test",
            cancellationToken,
            isAdmin: true);
        var access = host.Services.GetRequiredService<IAccountAccessService>();
        Assert.Equal(
            AccountAccessOutcome.Updated,
            await access.UpdateAsync(userId, new AccountAccessChange(true, ProductTiers.Premium), cancellationToken));

        foreach (var probe in new[] { AdministratorProbe, AnalyticsProbe })
        {
            using var granted = await GetAsync(browser, probe, forged: false, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, granted.StatusCode);

            // The current-user contract resolves on these policies and agrees with them.
            Assert.Equal(userId.ToString("D"), await granted.Content.ReadAsStringAsync(cancellationToken));
        }

        Assert.Equal(
            AccountAccessOutcome.Updated,
            await access.UpdateAsync(userId, new AccountAccessChange(false, ProductTiers.Free), cancellationToken));
        await AssertDeniedAsync(browser, cancellationToken);
    }

    private static async Task AssertDeniedAsync(AccountBrowser browser, CancellationToken cancellationToken)
    {
        foreach (var probe in new[] { AdministratorProbe, AnalyticsProbe })
        {
            using var denied = await GetAsync(browser, probe, forged: true, cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
            using var problem = JsonDocument.Parse(await denied.Content.ReadAsStringAsync(cancellationToken));
            Assert.Equal(ForbiddenType, problem.RootElement.GetProperty("type").GetString());
        }
    }

    /// <summary>
    /// A request that, alongside its real cookies, asserts administrator status and the
    /// premium tier in every place a browser controls.
    /// </summary>
    private static async Task<HttpResponseMessage> GetAsync(
        AccountBrowser browser,
        string path,
        bool forged,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (forged)
        {
            browser.Cookies["is_admin"] = "true";
            browser.Cookies["product_tier"] = ProductTiers.Premium;
            browser.Cookies["role"] = "administrator";
            request.Headers.Add("X-Grimoire-Administrator", "true");
            request.Headers.Add("X-Grimoire-Product-Tier", ProductTiers.Premium);
        }
        else
        {
            browser.Cookies.Remove("is_admin");
            browser.Cookies.Remove("product_tier");
            browser.Cookies.Remove("role");
        }

        return await browser.SendAsync(request, cancellationToken);
    }

    private async Task<PolicyHost> StartAsync(CancellationToken cancellationToken)
    {
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        var factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            new Dictionary<string, string?> { ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<Features.Accounts.Internal.Mail.IAccountMailer>(_mailer);
                    services.AddSingleton<IStartupFilter, PolicyProbeStartupFilter>();
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new PolicyHost(factory, client);
    }

    private sealed class PolicyHost(TargetWebApplicationFactory factory, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public IServiceProvider Services => factory.Services;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }

    /// <summary>
    /// Sets a probe endpoint carrying one Accounts policy before routing runs, so routing
    /// keeps it and the real gate, authentication, and authorization middleware decide.
    /// The endpoint returns the current-user contract's user ID.
    /// </summary>
    private sealed class PolicyProbeStartupFilter : IStartupFilter
    {
        private static readonly Dictionary<string, string> Probes = new(StringComparer.Ordinal)
        {
            [AdministratorProbe] = AccountsPolicies.InternalAdministrator,
            [AnalyticsProbe] = AccountsPolicies.AnalyticsCapability,
            [AuthenticatedProbe] = AccountsPolicies.AuthenticatedUser
        };

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(static (context, nextMiddleware) =>
                {
                    if (context.Request.Path.Value is { } path && Probes.TryGetValue(path, out var policy))
                    {
                        context.SetEndpoint(new Endpoint(
                            static context => context.Response.WriteAsync(
                                context.RequestServices.GetRequiredService<ICurrentUserAccessor>()
                                    .GetRequired().UserId.ToString("D")),
                            new EndpointMetadataCollection(new AuthorizeAttribute(policy)),
                            $"policy probe {policy}"));
                    }

                    return nextMiddleware(context);
                });
                next(app);
            };
        }
    }
}

/// <summary>
/// The policy handlers read only the persisted user the session resolved: claims that
/// assert a role or tier never satisfy them, and their absence never blocks them.
/// </summary>
public sealed class AccountPolicyClaimTests
{
    [Theory]
    [InlineData(AccountsPolicies.InternalAdministrator)]
    [InlineData(AccountsPolicies.AnalyticsCapability)]
    public async Task ClaimsNeverGrantOrDenyWhatThePersistedUserDecides(string policy)
    {
        using var factory = TargetWebApplicationFactory.Unreachable();
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();
        var userId = Guid.Parse("50000000-0000-0000-0000-000000000005");

        Claim[] forgedClaims =
        [
            new(TargetClaimTypes.Subject, userId.ToString("D")),
            new(ClaimTypes.Role, "administrator"),
            new("role", "admin"),
            new("is_admin", "true"),
            new("product_tier", ProductTiers.Premium),
            new("scope", "catalog:admin")
        ];
        var forged = await AuthorizeAsync(authorization, Principal(forgedClaims), Request(userId, isAdministrator: false, ProductTiers.Free), policy);
        Assert.False(forged.Succeeded);

        var persisted = await AuthorizeAsync(authorization, Principal([new Claim(TargetClaimTypes.Subject, userId.ToString("D"))]), Request(userId, isAdministrator: true, ProductTiers.Premium), policy);
        Assert.True(persisted.Succeeded);

        // A session for another user than the principal's subject resolves no persisted user.
        var mismatched = await AuthorizeAsync(authorization, Principal([new Claim(TargetClaimTypes.Subject, Guid.NewGuid().ToString("D"))]), Request(userId, isAdministrator: true, ProductTiers.Premium), policy);
        Assert.False(mismatched.Succeeded);
    }

    /// <summary>
    /// As the authorization middleware does: the request's user is the principal being
    /// authorized, and the request is the resource.
    /// </summary>
    private static Task<AuthorizationResult> AuthorizeAsync(
        IAuthorizationService authorization,
        ClaimsPrincipal user,
        DefaultHttpContext request,
        string policy)
    {
        request.User = user;
        return authorization.AuthorizeAsync(user, request, policy);
    }

    private static ClaimsPrincipal Principal(IEnumerable<Claim> claims)
    {
        return new ClaimsPrincipal(new ClaimsIdentity(claims, AccountSessionDefaults.Scheme, TargetClaimTypes.Subject, ClaimTypes.Role));
    }

    private static DefaultHttpContext Request(Guid userId, bool isAdministrator, string tier)
    {
        var now = DateTimeOffset.UtcNow;
        var context = new DefaultHttpContext();
        context.Features.Set(new AccountSessionFeature(new SessionPrincipal(
            Guid.NewGuid(),
            userId,
            "claims@example.test",
            isAdministrator,
            tier,
            "en-US",
            now,
            now,
            AuthenticationMethods.MagicLink,
            now.AddDays(14),
            false,
            null,
            Guid.NewGuid())));
        return context;
    }
}
