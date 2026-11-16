using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Internal;
using Grimoire.Server.Features.Accounts.Internal.External;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The <c>/auth</c> boundary with no platform database: the route table, the closed-gate
/// answers, the redacted fallback, and the provider configuration rules that fail startup
/// (design Decision 9). Ceremonies against a provider live in
/// <see cref="AccountExternalSignInPostgreSqlTests"/>.
/// </summary>
public sealed class ExternalSignInBoundaryTests
{
    private const string Authority = "http://127.0.0.1:9";

    /// <summary>
    /// Every <c>/auth</c> route is anonymous to the fallback policy, identity-gated, and
    /// outside the <c>/app-api</c> request-protection filters; the starts declare their
    /// rate limit and gate redirect; there is no GET start.
    /// </summary>
    [Fact]
    public void RouteTableDeclaresTheAuthBoundary()
    {
        using var factory = CreateFactory(open: false);
        var endpoints = factory.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.RoutePattern.RawText?.StartsWith("/auth", StringComparison.Ordinal) == true)
            .ToDictionary(
                static endpoint => $"{string.Join(',', endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])} {endpoint.RoutePattern.RawText}",
                StringComparer.Ordinal);

        Assert.Equal(
            ["* /auth/{**path}", "GET /auth/{slug}/complete", "POST /auth/{slug}", "POST /auth/{slug}/link"],
            endpoints.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, endpoint) in endpoints)
        {
            Assert.NotNull(endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>());
            Assert.Null(endpoint.Metadata.GetMetadata<ExpectedUserProtectionMetadata>());
            Assert.Null(endpoint.Metadata.GetMetadata<AntiforgeryProtectionMetadata>());
            Assert.DoesNotContain(
                endpoint.Metadata.GetOrderedMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>(),
                static data => data.Policy is not null);
            if (name != "* /auth/{**path}")
            {
                Assert.NotNull(endpoint.Metadata.GetMetadata<TargetIdentityGateMetadata>());
                Assert.NotNull(endpoint.Metadata.GetMetadata<TargetIdentityGateRedirectMetadata>());
            }
        }

        Assert.Equal(
            "identity-external-starts",
            endpoints["POST /auth/{slug}"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
        Assert.Equal(
            "identity-external-starts",
            endpoints["POST /auth/{slug}/link"].Metadata.GetMetadata<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()?.PolicyName);
    }

    /// <summary>
    /// While the gate is closed the two starts and the completion redirect to their fixed
    /// pages (a browser form post cannot show a Problem Details body); everything else
    /// under <c>/auth</c>, the callback included, keeps the <c>503</c>. Only a sign-in start
    /// whose query is exactly <c>continue=authorize</c> keeps Continue Authorization mode.
    /// </summary>
    [Theory]
    [InlineData("POST", "/auth/google", "/users/log-in?reason=external-unavailable")]
    [InlineData("POST", "/auth/google?continue=authorize", "/users/log-in?reason=external-unavailable&continue=authorize")]
    [InlineData("POST", "/auth/google?continue=AUTHORIZE", "/users/log-in?reason=external-unavailable")]
    [InlineData("POST", "/auth/google?continue=authorize&continue=x", "/users/log-in?reason=external-unavailable")]
    [InlineData("POST", "/auth/google/link", "/users/settings?reason=external-link-failed")]
    [InlineData("POST", "/auth/google/link?continue=authorize", "/users/settings?reason=external-link-failed")]
    [InlineData("GET", "/auth/google/complete", "/users/log-in?reason=external-unavailable")]
    [InlineData("GET", "/auth/google/complete?continue=authorize", "/users/log-in?reason=external-unavailable")]
    [InlineData("GET", "/auth/google/callback?code=x&state=y", null)]
    [InlineData("GET", "/auth/google", null)]
    public async Task ClosedGateRedirectsTheBrowserNavigationsAndRefusesTheRest(string method, string path, string? location)
    {
        using var factory = CreateFactory(open: false, providers: true);
        using var client = factory.CreateRawClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
        {
            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = "x" });
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        AssertAuthHeaders(response);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        if (location is null)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            using var problem = JsonDocument.Parse(body);
            Assert.Equal(TargetIdentityGate.IdentityUnavailableType, problem.RootElement.GetProperty("type").GetString());
        }
        else
        {
            Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
            Assert.Equal(location, response.Headers.Location!.OriginalString);
            Assert.Empty(body);
        }
    }

    [Theory]
    [InlineData("GET", "/auth/google")]
    [InlineData("PUT", "/auth/google")]
    [InlineData("DELETE", "/auth/google/link")]
    [InlineData("POST", "/auth/google/complete")]
    [InlineData("GET", "/auth/google/remote-sign-out")]
    [InlineData("GET", "/auth/google/signed-out")]
    [InlineData("GET", "/auth/raw-path-secret-0b11/deeper?secret=raw-query-secret-77a2")]
    public async Task AnyOtherAuthRequestIsTheRedacted404(string method, string path)
    {
        using var factory = CreateFactory(open: true, providers: true);
        using var client = factory.CreateRawClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("raw-path-secret", body, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-query-secret", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<html", body, StringComparison.OrdinalIgnoreCase);
        AssertAuthHeaders(response);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task EachConfiguredProviderIsOneOpenIdConnectScheme()
    {
        using var factory = CreateFactory(open: false, providers: true);
        var schemes = (await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync())
            .Select(static scheme => scheme.Name)
            .Where(static name => name.StartsWith(ExternalAuthentication.SchemePrefix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);

        Assert.Equal(["GrimoireOidc.google", "GrimoireOidc.okta-dev"], schemes);
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>>()
            .Get("GrimoireOidc.google");
        Assert.Equal("code", options.ResponseType);
        Assert.Equal("query", options.ResponseMode);
        Assert.True(options.UsePkce);
        Assert.False(options.SaveTokens);
        Assert.True(options.GetClaimsFromUserInfoEndpoint);
        Assert.False(options.MapInboundClaims);
        Assert.Equal("/auth/google/callback", options.CallbackPath.Value);
        Assert.Equal(ExternalTicketHandler.SchemeName, options.SignInScheme);
        Assert.Equal(Microsoft.AspNetCore.Authentication.OpenIdConnect.PushedAuthorizationBehavior.Disable, options.PushedAuthorizationBehavior);
        Assert.False(options.RequireHttpsMetadata);

        // client_secret_basic: the handler redeems the code itself, and the backchannel
        // moves the secret from the form body into the Authorization header.
        Assert.Equal("google-secret", options.ClientSecret);
        Assert.IsType<ClientSecretBasicHandler>(options.BackchannelHttpHandler);
        Assert.False(options.RemoteSignOutPath.HasValue);
        Assert.False(options.SignedOutCallbackPath.HasValue);
        Assert.Equal(SameSiteMode.Lax, options.CorrelationCookie.SameSite);
        Assert.Equal(SameSiteMode.Lax, options.NonceCookie.SameSite);
        Assert.Equal(["openid", "profile", "email"], options.Scope);
        Assert.Equal(
            "okta-secret",
            factory.Services
                .GetRequiredService<IOptionsMonitor<Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectOptions>>()
                .Get("GrimoireOidc.okta-dev")
                .ClientSecret);
    }

    /// <summary>A provider configuration that breaks a Decision 9 rule fails startup, and the rule is named.</summary>
    [Theory]
    [InlineData("google", "http://accounts.example.test", "client_secret_basic", "s3cr3t-value", "https")]
    [InlineData("google", "https://accounts.example.test/?x=1", "client_secret_basic", "s3cr3t-value", "Authority")]
    [InlineData("google", "https://user:pw@accounts.example.test", "client_secret_basic", "s3cr3t-value", "Authority")]
    [InlineData("google", "http://localhost:4100", "client_secret_basic", "s3cr3t-value", "own issuer")]
    [InlineData("google", "http://127.0.0.1:4100", "client_secret_basic", "s3cr3t-value", "own issuer")]
    [InlineData("Google", "https://accounts.example.test", "client_secret_basic", "s3cr3t-value", "slug")]
    [InlineData("google", "https://accounts.example.test", "client_secret_basic", null, "ClientSecret")]
    [InlineData("google", "https://accounts.example.test", "none", "s3cr3t-value", "ClientSecret")]
    [InlineData("google", "https://accounts.example.test", "private_key_jwt", "s3cr3t-value", "ClientAuthenticationMethod")]
    public void InvalidProviderConfigurationFailsStartup(string slug, string authority, string method, string? secret, string rule)
    {
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [$"Identity:ExternalProviders:{slug}:Authority"] = authority,
            [$"Identity:ExternalProviders:{slug}:ClientId"] = "client",
            [$"Identity:ExternalProviders:{slug}:ClientSecret"] = secret,
            [$"Identity:ExternalProviders:{slug}:ClientAuthenticationMethod"] = method,
            [$"Identity:ExternalProviders:{slug}:Label"] = "Provider"
        };
        using var factory = CreateFactory(open: false, settings: settings);

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var options = new AccountsOptions { Issuer = "http://localhost:4100" };
        options.ExternalProviders[slug] = new ExternalProviderOptions
        {
            Authority = authority,
            ClientId = "client",
            ClientSecret = secret,
            ClientAuthenticationMethod = method,
            Label = "Provider"
        };
        var result = new AccountsOptionsValidator(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
        {
            EnvironmentName = Environments.Development
        }).Validate(Options.DefaultName, options);
        Assert.True(result.Failed);
        Assert.Contains(rule, result.FailureMessage, StringComparison.OrdinalIgnoreCase);
        if (secret is not null)
        {
            Assert.DoesNotContain(secret, result.FailureMessage, StringComparison.Ordinal);
        }
    }

    private static void AssertAuthHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    private static TargetWebApplicationFactory CreateFactory(
        bool open,
        bool providers = false,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        var all = new Dictionary<string, string?>(settings ?? new Dictionary<string, string?>(), StringComparer.Ordinal);
        if (providers)
        {
            all["Identity:ExternalProviders:google:Authority"] = Authority;
            all["Identity:ExternalProviders:google:ClientId"] = "google-client";
            all["Identity:ExternalProviders:google:ClientSecret"] = "google-secret";
            all["Identity:ExternalProviders:google:Label"] = "Google";
            all["Identity:ExternalProviders:okta-dev:Authority"] = "https://dev-123.okta.example.test";
            all["Identity:ExternalProviders:okta-dev:ClientId"] = "okta-client";
            all["Identity:ExternalProviders:okta-dev:ClientSecret"] = "okta-secret";
            all["Identity:ExternalProviders:okta-dev:ClientAuthenticationMethod"] = "client_secret_post";
            all["Identity:ExternalProviders:okta-dev:Label"] = "Okta";
        }

        return TargetWebApplicationFactory.Unreachable(all, builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureTestServices(services =>
            {
                if (open)
                {
                    AccountTestHosts.AddInMemorySessions(services, new InMemoryBrowserSessionStore());
                }
            });
        });
    }
}
