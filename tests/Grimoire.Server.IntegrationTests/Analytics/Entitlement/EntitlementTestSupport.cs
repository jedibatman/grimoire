using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Analytics.Internal.Http.Admin;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Template;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>The entitlement lane's own PostgreSQL collection and container.</summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsEntitlementPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-entitlement-postgresql";
}

/// <summary>
/// An analytics gate that answers a fixed closed state and counts every observation, so an HTTP
/// test can show that product access works without consulting it. <see cref="ApplyAsync"/> also
/// puts the database itself in that state, so the <c>grant-analytics</c> tests, which resolve the
/// real probe, run against a closed gate too.
/// </summary>
internal sealed class ClosedAnalyticsStateProbe(AnalyticsState state) : IAnalyticsStateProbe
{
    private int _calls;

    public AnalyticsState State { get; } = state;

    public int Calls => Volatile.Read(ref _calls);

    public Task<AnalyticsStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(new AnalyticsStateResult(
            State,
            State == AnalyticsState.Absent ? AnalyticsStateReasons.ShapeAbsent : AnalyticsStateReasons.ShapeIncompatible));
    }

    /// <summary>
    /// <see cref="AnalyticsState.Absent"/>: no <c>analytics</c> shape row.
    /// <see cref="AnalyticsState.Incompatible"/>: a row naming a manifest version no build has.
    /// </summary>
    public Task ApplyAsync(PostgreSqlFixture fixture, CancellationToken cancellationToken) =>
        fixture.ExecuteAdminAsync(
            "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'analytics';" +
            (State == AnalyticsState.Incompatible
                ? " INSERT INTO grimoire_platform.shape_versions (shape, manifest_version, stamped_at) VALUES ('analytics', 'v999', now());"
                : string.Empty),
            cancellationToken);

    /// <summary>Replaces any registered analytics gate with this one.</summary>
    public void Register(IServiceCollection services)
    {
        services.RemoveAll<IAnalyticsStateProbe>();
        services.AddSingleton<IAnalyticsStateProbe>(this);
    }
}

/// <summary>
/// Puts an analytics-capability probe in front of the real pipeline; the product-access
/// routes themselves are the application's own. A startup filter cannot add endpoints to the
/// application's route table, so it builds the probe on its own route builder, matches the
/// request against it, and sets the matched endpoint and its route values before routing
/// runs. Routing then keeps that endpoint, and the application's own gate, authentication,
/// authorization, endpoint filters, and Problem Details decide, as for a mapped route.
/// </summary>
internal sealed class EntitlementRoutesStartupFilter : IStartupFilter
{
    /// <summary>
    /// A route under <see cref="AccountsPolicies.AnalyticsCapability"/> that answers the
    /// current user's identifier, standing in for the dashboard route.
    /// </summary>
    public const string AnalyticsProbe = "/app-api/__probe/analytics-capability";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            var routes = new Lazy<IReadOnlyList<(RouteEndpoint Endpoint, TemplateMatcher Matcher)>>(
                () => Build(app.ApplicationServices),
                LazyThreadSafetyMode.ExecutionAndPublication);
            app.Use((context, nextMiddleware) =>
            {
                foreach (var (endpoint, matcher) in routes.Value)
                {
                    var values = new RouteValueDictionary();
                    var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                    if (matcher.TryMatch(context.Request.Path, values) &&
                        (methods is null || methods.Contains(context.Request.Method, StringComparer.OrdinalIgnoreCase)))
                    {
                        context.Request.RouteValues = values;
                        context.SetEndpoint(endpoint);
                        break;
                    }
                }

                return nextMiddleware(context);
            });
            next(app);
        };
    }

    private static IReadOnlyList<(RouteEndpoint, TemplateMatcher)> Build(IServiceProvider services)
    {
        var builder = new TestRouteBuilder(services);
        builder
            .MapGet(AnalyticsProbe, static (ICurrentUserAccessor users) => users.GetRequired().UserId.ToString("D"))
            .RequireAuthorization(AccountsPolicies.AnalyticsCapability);

        return
        [
            .. builder.DataSources
                .SelectMany(static source => source.Endpoints)
                .OfType<RouteEndpoint>()
                .Select(static endpoint => (endpoint, new TemplateMatcher(
                    new RouteTemplate(endpoint.RoutePattern),
                    new RouteValueDictionary())))
        ];
    }

    private sealed class TestRouteBuilder(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(services);
    }
}

/// <summary>
/// The real web host on a migrated fixture database, with the analytics-capability probe in
/// front (<see cref="EntitlementRoutesStartupFilter"/>), a capturing mailer for magic-link sign-in,
/// the stub authorization for bearer tokens, and a log capture.
/// </summary>
internal sealed class EntitlementHost : IAsyncDisposable
{
    public const string Json = "application/json";
    public const string Problem = "application/problem+json";
    public const string LookupPath = AnalyticsProductAccessEndpoints.LookupPath;
    public const string ConsolePath = "/app-api/admin/operations/console";

    private readonly PostgreSqlFixture _fixture;
    private readonly StubAuthorizationSession _session;

    private EntitlementHost(
        PostgreSqlFixture fixture,
        GrimoireWebApplicationFactory factory,
        HttpClient client,
        CapturingAccountMailer mailer,
        StubAuthorizationSession session,
        TestLogCollectorProvider logs)
    {
        _fixture = fixture;
        _session = session;
        Factory = factory;
        Client = client;
        Mailer = mailer;
        Logs = logs;
    }

    public GrimoireWebApplicationFactory Factory { get; }

    public HttpClient Client { get; }

    public CapturingAccountMailer Mailer { get; }

    public TestLogCollectorProvider Logs { get; }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <param name="fixture">The database, reset and migrated first.</param>
    /// <param name="analytics">A closed analytics state to put the database and the host's gate in.</param>
    public static async Task<EntitlementHost> StartAsync(
        PostgreSqlFixture fixture,
        ClosedAnalyticsStateProbe? analytics = null)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        if (analytics is not null)
        {
            await analytics.ApplyAsync(fixture, Cancellation);
        }

        var mailer = new CapturingAccountMailer();
        var session = new StubAuthorizationSession();
        var logs = new TestLogCollectorProvider();
        var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<IAccountMailer>(mailer);
                    ProviderFlowTestSupport.UseStubAuthorization(services, session);
                    services.AddSingleton<IStartupFilter, EntitlementRoutesStartupFilter>();
                    analytics?.Register(services);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, Cancellation);
        return new EntitlementHost(fixture, factory, client, mailer, session, logs);
    }

    /// <summary>A browser signed in by magic link as a new user with the given access.</summary>
    public async Task<(AccountBrowser Browser, Guid UserId)> SignInAsync(
        string email,
        bool administrator = false,
        string tier = ProductTiers.Free)
    {
        var browser = new AccountBrowser(Client);
        var userId = await browser.SignInAsync(Mailer, email, Cancellation);
        await ExecuteAsync(
            $"UPDATE public.users SET is_admin = {(administrator ? "true" : "false")}, product_tier = '{tier}' WHERE id = '{userId}'");
        return (browser, userId);
    }

    /// <summary>A bearer access token for <paramref name="userId"/> through the documentation client.</summary>
    public async Task<string> BearerTokenAsync(Guid userId)
    {
        _session.UserId = userId;
        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            Client,
            ProviderAuthorizationRequest.ForDocumentationClient("openid profile email"),
            Cancellation);
        return tokens.AccessToken;
    }

    public static Task<HttpResponseMessage> LookupAsync(AccountBrowser browser, string? body) =>
        SendAsync(browser, HttpMethod.Post, LookupPath, body);

    public static Task<HttpResponseMessage> UpdateAsync(AccountBrowser browser, string userId, string? body) =>
        SendAsync(browser, HttpMethod.Patch, $"{AnalyticsProductAccessEndpoints.Prefix}/users/{userId}", body);

    public static Task<HttpResponseMessage> UpdateAsync(AccountBrowser browser, Guid userId, string tier, bool administrator) =>
        UpdateAsync(browser, userId.ToString("D"), UpdateBody(tier, administrator));

    public static string UpdateBody(string tier, bool administrator) =>
        JsonSerializer.Serialize(new { productTier = tier, isAdministrator = administrator });

    public static string LookupBody(string email) => JsonSerializer.Serialize(new { email });

    /// <summary>
    /// An unsafe JSON request from <paramref name="browser"/> with its cookies, antiforgery
    /// token, and expected user, as the SPA sends it.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        string? body,
        bool antiforgery = true,
        bool expectedUser = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, Json);
        }

        if (antiforgery && browser.AntiforgeryToken is { } token)
        {
            request.Headers.Add("X-XSRF-TOKEN", token);
        }

        if (expectedUser && browser.ExpectedUser is { } expected)
        {
            request.Headers.Add("X-Grimoire-Expected-User", expected.ToString("D"));
        }

        return await browser.SendAsync(request, Cancellation);
    }

    public static async Task<HttpStatusCode> ProbeAsync(AccountBrowser browser)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, EntitlementRoutesStartupFilter.AnalyticsProbe);
        using var response = await browser.SendAsync(request, Cancellation);
        return response.StatusCode;
    }

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode status, string contentType)
    {
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(body);
    }

    /// <summary>The validation <c>400</c>'s errors, member by member.</summary>
    public static async Task<Dictionary<string, string[]>> ReadValidationAsync(HttpResponseMessage response)
    {
        using var problem = await ReadJsonAsync(response, HttpStatusCode.BadRequest, Problem);
        Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
        return problem.RootElement.GetProperty("errors").EnumerateObject().ToDictionary(
            static member => member.Name,
            static member => member.Value.EnumerateArray().Select(static message => message.GetString()!).ToArray(),
            StringComparer.Ordinal);
    }

    public static async Task<string> ReadProblemTypeAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        using var problem = await ReadJsonAsync(response, status, Problem);
        return problem.RootElement.GetProperty("type").GetString()!;
    }

    /// <summary>A user that never signed in, confirmed unless <paramref name="confirmed"/> is false.</summary>
    public Task<Guid> CreateUserAsync(string email, bool confirmed = true) =>
        ProviderFlowTestSupport.CreateUserAsync(_fixture, email, Cancellation, confirmed: confirmed);

    public Task ExecuteAsync(string sql) => _fixture.ExecuteAdminAsync(sql, Cancellation);

    public Task<T> ScalarAsync<T>(string sql) => _fixture.ScalarAdminAsync<T>(sql, Cancellation);

    /// <summary>Every user's identifier, tier, and administrator status, in identifier order.</summary>
    public Task<string> AccessAsync() =>
        ScalarAsync<string>(
            "SELECT coalesce(string_agg(id::text || '|' || product_tier || '|' || is_admin::text, ',' ORDER BY id), '') FROM public.users");

    public void AssertNoEmailLogged(params string[] emails)
    {
        foreach (var email in emails)
        {
            Assert.All(Logs.Entries, entry =>
                Assert.DoesNotContain(email, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        Logs.Dispose();
    }
}
