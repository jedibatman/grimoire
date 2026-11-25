using System.Net;
using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Analytics.Internal.Http.Events;
using Grimoire.Server.Features.Analytics.Internal.Http.Usage;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Analytics.Entitlement;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Analytics.ProductEvents;

/// <summary>The product-event lane's own PostgreSQL collection and container.</summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsEventsPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "analytics-events-postgresql";
}

/// <summary>
/// The real web host on a migrated fixture database, with the analytics module's own
/// product-event and usage routes, a capturing mailer for magic-link sign-in, the stub
/// authorization for bearer tokens, and a log capture.
/// </summary>
internal sealed class AnalyticsRoutesHost : IAsyncDisposable
{
    public const string Json = "application/json";
    public const string Problem = "application/problem+json";
    public const string EventsPath = AnalyticsProductEventEndpoints.Path;
    public const string UsagePath = AnalyticsUsageEndpoints.UsagePath;

    private readonly PostgreSqlFixture _fixture;
    private readonly StubAuthorizationSession _session;

    private AnalyticsRoutesHost(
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
    /// <param name="analytics">A closed analytics state to put the database in; the real gate then reads it.</param>
    /// <param name="configure">Test services registered after the application's, so they can replace a source.</param>
    public static async Task<AnalyticsRoutesHost> StartAsync(
        PostgreSqlFixture fixture,
        ClosedAnalyticsStateProbe? analytics = null,
        Action<IServiceCollection>? configure = null)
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
                    configure?.Invoke(services);
                });
            });
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, Cancellation);
        return new AnalyticsRoutesHost(fixture, factory, client, mailer, session, logs);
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

    /// <summary>A user that never signed in.</summary>
    public Task<Guid> CreateUserAsync(string email) =>
        ProviderFlowTestSupport.CreateUserAsync(_fixture, email, Cancellation);

    /// <summary>
    /// An event post from <paramref name="browser"/> with its cookies, antiforgery token, and
    /// expected user, as the SPA sends it.
    /// </summary>
    public static Task<HttpResponseMessage> PostEventAsync(
        AccountBrowser browser,
        string? body,
        bool antiforgery = true,
        bool expectedUser = true,
        string mediaType = Json) =>
        SendAsync(
            browser,
            HttpMethod.Post,
            EventsPath,
            body is null ? null : new StringContent(body, Encoding.UTF8, mediaType),
            antiforgery,
            expectedUser);

    public static async Task<HttpResponseMessage> SendAsync(
        AccountBrowser browser,
        HttpMethod method,
        string path,
        HttpContent? content,
        bool antiforgery = true,
        bool expectedUser = true)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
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

    public static async Task<HttpResponseMessage> GetUsageAsync(AccountBrowser browser)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, UsagePath);
        return await browser.SendAsync(request, Cancellation);
    }

    public static async Task<JsonDocument> ReadJsonAsync(HttpResponseMessage response, HttpStatusCode status, string contentType)
    {
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal(contentType, response.Content.Headers.ContentType?.MediaType);
        return JsonDocument.Parse(body);
    }

    public static async Task AssertNoContentAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.True(response.StatusCode == HttpStatusCode.NoContent, $"expected 204, got {(int)response.StatusCode}: {body}");
        Assert.Empty(body);
    }

    /// <summary>The validation <c>400</c>'s errors, member by member, in the answer's order.</summary>
    public static async Task<IReadOnlyList<KeyValuePair<string, string[]>>> ReadValidationAsync(HttpResponseMessage response)
    {
        using var problem = await ReadJsonAsync(response, HttpStatusCode.BadRequest, Problem);
        Assert.Equal("urn:grimoire:problem:validation", problem.RootElement.GetProperty("type").GetString());
        return
        [
            .. problem.RootElement.GetProperty("errors").EnumerateObject().Select(static member =>
                KeyValuePair.Create(member.Name, member.Value.EnumerateArray().Select(static message => message.GetString()!).ToArray()))
        ];
    }

    public static async Task<string> ReadProblemTypeAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        using var problem = await ReadJsonAsync(response, status, Problem);
        return problem.RootElement.GetProperty("type").GetString()!;
    }

    /// <summary>The analytics-unavailable <c>503</c>'s state token, after checking its fixed members.</summary>
    public static async Task<string> ReadUnavailableStateAsync(HttpResponseMessage response)
    {
        using var problem = await ReadJsonAsync(response, HttpStatusCode.ServiceUnavailable, Problem);
        var root = problem.RootElement;
        Assert.Equal("urn:grimoire:problem:analytics-unavailable", root.GetProperty("type").GetString());
        Assert.Equal("Analytics is unavailable.", root.GetProperty("title").GetString());
        Assert.Equal(503, root.GetProperty("status").GetInt32());
        return root.GetProperty("analyticsState").GetString()!;
    }

    public Task ExecuteAsync(string sql) => _fixture.ExecuteAdminAsync(sql, Cancellation);

    public Task<T> ScalarAsync<T>(string sql) => _fixture.ScalarAdminAsync<T>(sql, Cancellation);

    public Task<long> ProductEventCountAsync() => ScalarAsync<long>("SELECT count(*) FROM public.product_events");

    /// <summary>The entries of one analytics event.</summary>
    public CapturedLogEntry[] Events(int eventId) => [.. Logs.Entries.Where(entry => entry.EventId.Id == eventId)];

    /// <summary>No captured entry mentions any of <paramref name="values"/>.</summary>
    public void AssertNotLogged(params string[] values)
    {
        foreach (var value in values)
        {
            Assert.All(Logs.Entries, entry =>
                Assert.DoesNotContain(value, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        Logs.Dispose();
    }
}
