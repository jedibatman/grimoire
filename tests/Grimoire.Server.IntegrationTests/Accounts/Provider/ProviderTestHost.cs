using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Grimoire.Server.Features.Accounts.Internal.Mail;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// The real web host on a migrated <see cref="PostgreSqlFixture"/> database, with a
/// movable clock, a capturing mailer, and either the stub authorization (the default) or
/// the real authorization endpoint behind a magic-link browser sign-in. Disposing it stops
/// web; the database stays as it is.
/// </summary>
internal sealed class ProviderTestHost : IAsyncDisposable
{
    private ProviderTestHost(
        TargetWebApplicationFactory factory,
        HttpClient client,
        StubAuthorizationSession session,
        ProviderTestClock clock,
        TestLogCollectorProvider logs,
        CapturingAccountMailer mailer)
    {
        Factory = factory;
        Client = client;
        Session = session;
        Clock = clock;
        Logs = logs;
        Mailer = mailer;
    }

    public TargetWebApplicationFactory Factory { get; }

    public HttpClient Client { get; }

    public StubAuthorizationSession Session { get; }

    public ProviderTestClock Clock { get; }

    public TestLogCollectorProvider Logs { get; }

    public CapturingAccountMailer Mailer { get; }

    public IServiceProvider Services => Factory.Services;

    /// <summary>
    /// Resets and migrates the fixture (unless <paramref name="reset"/> is false), then
    /// starts web and waits until its readiness gate opens. With
    /// <paramref name="stubAuthorization"/> false the real authorization endpoint runs,
    /// and <see cref="SignInThroughBrowserAsync"/> drives it.
    /// </summary>
    public static async Task<ProviderTestHost> StartAsync(
        PostgreSqlFixture fixture,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? settings = null,
        bool reset = true,
        ProviderTestClock? clock = null,
        bool stubAuthorization = true,
        IStartupFilter? startupFilter = null)
    {
        if (reset)
        {
            await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
            await fixture.MigrateAsync(cancellationToken);
        }

        var session = new StubAuthorizationSession();
        var mailer = new CapturingAccountMailer();
        clock ??= new ProviderTestClock();
        var logs = new TestLogCollectorProvider();
        var allSettings = new Dictionary<string, string?> { ["Target:Platform:ReadinessPollInterval"] = "00:00:00.100" };
        foreach (var (name, value) in settings ?? new Dictionary<string, string?>())
        {
            allSettings[name] = value;
        }

        var factory = new TargetWebApplicationFactory(
            fixture.TargetWebConnectionString,
            allSettings,
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<TimeProvider>(clock);
                    services.AddSingleton<IAccountMailer>(mailer);
                    if (stubAuthorization)
                    {
                        ProviderFlowTestSupport.UseStubAuthorization(services, session);
                    }
                });
            });
        if (startupFilter is not null)
        {
            factory.StartupFilters.Add(startupFilter);
        }

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new ProviderTestHost(factory, client, session, clock, logs, mailer);
    }

    public async Task<HttpStatusCode> UserInfoStatusAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ProviderDefaults.UserInfoPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await Client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    public Task<HttpResponseMessage> RefreshAsync(string refreshToken, CancellationToken cancellationToken)
    {
        return ProviderFlowTestSupport.RefreshAsync(
            Client,
            ProviderFlowTestSupport.DocumentationClientId,
            refreshToken,
            cancellationToken);
    }

    /// <summary>An authorization-code flow for the documentation client as <paramref name="userId"/>.</summary>
    public Task<ProviderTokens> SignInAsync(
        Guid userId,
        CancellationToken cancellationToken,
        string scope = "openid profile email cards:read")
    {
        Session.UserId = userId;
        return ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            Client,
            ProviderAuthorizationRequest.ForDocumentationClient(scope),
            cancellationToken);
    }

    /// <summary>
    /// The real path: a browser signs in by magic link as <paramref name="email"/>, the
    /// real authorization endpoint issues a code for <paramref name="request"/>, and the
    /// client redeems it, authenticating with <paramref name="authenticateClient"/> when
    /// given. Returns the browser, the user, the code, and the tokens.
    /// </summary>
    public async Task<(AccountBrowser Browser, Guid UserId, string Code, ProviderTokens Tokens)> SignInThroughBrowserAsync(
        string email,
        ProviderAuthorizationRequest request,
        CancellationToken cancellationToken,
        Action<HttpRequestMessage>? authenticateClient = null)
    {
        var browser = new AccountBrowser(Client);
        var userId = await browser.SignInAsync(Mailer, email, cancellationToken);
        string code;
        using (var authorize = new HttpRequestMessage(HttpMethod.Get, request.ToUri()))
        using (var response = await browser.SendAsync(authorize, cancellationToken))
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.Redirect, $"authorize returned {(int)response.StatusCode}: {body}");
            var location = response.Headers.Location!;
            Assert.StartsWith(request.RedirectUri + "?", location.ToString(), StringComparison.Ordinal);
            code = QueryHelpers.ParseQuery(location.Query)[Parameters.Code].ToString();
            Assert.False(string.IsNullOrEmpty(code));
        }

        using var redeemed = await ProviderFlowTestSupport.PostFormAsync(
            Client,
            ProviderDefaults.TokenPath,
            new Dictionary<string, string?>
            {
                [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                [Parameters.ClientId] = authenticateClient is null ? request.ClientId : null,
                [Parameters.Code] = code,
                [Parameters.RedirectUri] = request.RedirectUri,
                [Parameters.CodeVerifier] = request.Pkce.Verifier
            },
            cancellationToken,
            authenticateClient);
        return (browser, userId, code, await ProviderFlowTestSupport.ReadTokensAsync(redeemed, cancellationToken));
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Factory.DisposeAsync();
        Logs.Dispose();
    }

    /// <summary>A <c>client_secret_basic</c> header value, form-encoding both parts as RFC 6749 requires.</summary>
    public static AuthenticationHeaderValue BasicAuthentication(string clientId, string secret)
    {
        var credentials = $"{Uri.EscapeDataString(clientId)}:{Uri.EscapeDataString(secret)}";
        return new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(credentials)));
    }

    public static Dictionary<string, string?> TokenForm(string token) => new() { [Parameters.Token] = token };
}
