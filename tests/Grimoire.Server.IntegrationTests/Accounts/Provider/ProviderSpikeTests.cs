using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Grimoire.Server.IntegrationTests.Accounts.Provider;

/// <summary>
/// The Decision 12 stop-condition spikes: <c>offline_access</c> suppression with refresh
/// tokens still issued, the UserInfo <c>401</c> shape, the app <see cref="TimeProvider"/>
/// driving OpenIddict lifetimes, and the advertised issuer.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class ProviderSpikeTests(PostgreSqlFixture fixture)
{
    private readonly StubAuthorizationSession _session = new();
    private readonly ProviderTestClock _clock = new();

    [Fact]
    public async Task DiscoveryHidesOfflineAccessAndAdvertisesTheConfiguredIssuer()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        using var response = await host.Client.GetAsync(ProviderDefaults.ConfigurationPath, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine(body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var discovery = JsonElement.Parse(body);

        Assert.Equal("http://localhost:4100/", discovery.GetProperty("issuer").GetString());
        Assert.Equal("http://localhost:4100/openid/authorize", discovery.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("http://localhost:4100/oauth/token", discovery.GetProperty("token_endpoint").GetString());
        Assert.Equal("http://localhost:4100/oauth/revoke", discovery.GetProperty("revocation_endpoint").GetString());
        Assert.Equal("http://localhost:4100/oauth/introspect", discovery.GetProperty("introspection_endpoint").GetString());
        Assert.Equal("http://localhost:4100/openid/userinfo", discovery.GetProperty("userinfo_endpoint").GetString());
        Assert.Equal("http://localhost:4100/openid/jwks", discovery.GetProperty("jwks_uri").GetString());

        using var jwksResponse = await host.Client.GetAsync(ProviderDefaults.JsonWebKeySetPath, cancellationToken);
        var jwksBody = await jwksResponse.Content.ReadAsStringAsync(cancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine(jwksBody);
        var key = Assert.Single(JsonElement.Parse(jwksBody).GetProperty("keys").EnumerateArray());
        Assert.Equal(
            ["alg", "e", "kid", "kty", "n", "use"],
            key.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        Assert.Equal("RSA", key.GetProperty("kty").GetString());
        Assert.Equal(
            ApiScopes.All.Order(StringComparer.Ordinal),
            Strings(discovery, "scopes_supported").Order(StringComparer.Ordinal));
        Assert.Equal(["S256"], Strings(discovery, "code_challenge_methods_supported"));
        Assert.Equal(["query"], Strings(discovery, "response_modes_supported"));
        Assert.Equal(["RS512"], Strings(discovery, "id_token_signing_alg_values_supported"));
        Assert.Equal(["login", "none"], Strings(discovery, "prompt_values_supported").Order(StringComparer.Ordinal));
        Assert.Equal(
            ["client_secret_basic", "client_secret_post"],
            Strings(discovery, "introspection_endpoint_auth_methods_supported").Order(StringComparer.Ordinal));
        Assert.Equal(
            ["client_secret_basic", "client_secret_post", "none"],
            Strings(discovery, "token_endpoint_auth_methods_supported").Order(StringComparer.Ordinal));
        Assert.Equal(
            ["client_secret_basic", "client_secret_post", "none"],
            Strings(discovery, "revocation_endpoint_auth_methods_supported").Order(StringComparer.Ordinal));
        Assert.Equal(
            ["email", "email_verified", "preferred_username", "sub"],
            Strings(discovery, "claims_supported").Order(StringComparer.Ordinal));
        Assert.False(discovery.TryGetProperty("registration_endpoint", out _));
    }

    [Fact]
    public async Task RefreshTokensAreIssuedWhileNoClientVisibleScopeListsOfflineAccess()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        _session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "reader@example.test", cancellationToken);

        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            host.Client,
            ProviderAuthorizationRequest.ForDocumentationClient(),
            cancellationToken);
        TestContext.Current.TestOutputHelper?.WriteLine($"token response members: {string.Join(", ", tokens.Document.EnumerateObject().Select(static member => member.Name))}; scope: {tokens.Scope ?? "(absent)"}");

        Assert.NotNull(tokens.RefreshToken);
        Assert.NotNull(tokens.IdToken);
        AssertNoOfflineAccess(tokens);

        // The ID token is RS512, and the access token is a plain signed at+jwt.
        Assert.Equal("RS512", ProviderFlowTestSupport.DecodeHeader(tokens.IdToken!).GetProperty("alg").GetString());
        var accessHeader = ProviderFlowTestSupport.DecodeHeader(tokens.AccessToken);
        Assert.Equal("at+jwt", accessHeader.GetProperty("typ").GetString());
        var access = ProviderFlowTestSupport.DecodePayload(tokens.AccessToken);
        Assert.Equal("http://localhost:4100/", access.GetProperty("iss").GetString());
        Assert.False(access.TryGetProperty("email", out _));
        Assert.False(access.TryGetProperty("preferred_username", out _));

        // A refresh rotates and stays free of offline_access too.
        using var refreshed = await ProviderFlowTestSupport.RefreshAsync(
            host.Client,
            ProviderFlowTestSupport.DocumentationClientId,
            tokens.RefreshToken!,
            cancellationToken);
        Assert.Equal("no-store", refreshed.Headers.CacheControl?.ToString());
        Assert.Contains("no-cache", refreshed.Headers.Pragma.ToString(), StringComparison.Ordinal);
        var rotated = await ProviderFlowTestSupport.ReadTokensAsync(refreshed, cancellationToken);
        Assert.NotNull(rotated.RefreshToken);
        Assert.NotEqual(tokens.RefreshToken, rotated.RefreshToken);
        AssertNoOfflineAccess(rotated);

        // The redeemed refresh token fails at once: zero reuse leeway.
        Assert.Equal(HttpStatusCode.OK, await UserInfoStatusAsync(host.Client, rotated.AccessToken, cancellationToken));
        Assert.Equal(HttpStatusCode.OK, await UserInfoStatusAsync(host.Client, tokens.AccessToken, cancellationToken));
        using (var replay = await ProviderFlowTestSupport.RefreshAsync(
            host.Client,
            ProviderFlowTestSupport.DocumentationClientId,
            tokens.RefreshToken!,
            cancellationToken))
        {
            await AssertProtocolErrorAsync(replay, HttpStatusCode.BadRequest, Errors.InvalidGrant, cancellationToken);
        }

        // The replay revoked every remaining token of the authorization: the rotated
        // refresh token and the access tokens issued with it and before it.
        using (var rotatedRefresh = await ProviderFlowTestSupport.RefreshAsync(
            host.Client,
            ProviderFlowTestSupport.DocumentationClientId,
            rotated.RefreshToken!,
            cancellationToken))
        {
            await AssertProtocolErrorAsync(rotatedRefresh, HttpStatusCode.BadRequest, Errors.InvalidGrant, cancellationToken);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await UserInfoStatusAsync(host.Client, rotated.AccessToken, cancellationToken));
        Assert.Equal(HttpStatusCode.Unauthorized, await UserInfoStatusAsync(host.Client, tokens.AccessToken, cancellationToken));

        // Explicitly requested offline_access is accepted and suppressed the same way.
        var explicitRequest = ProviderAuthorizationRequest.ForDocumentationClient("openid offline_access cards:read");
        var explicitTokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(host.Client, explicitRequest, cancellationToken);
        Assert.NotNull(explicitTokens.RefreshToken);
        AssertNoOfflineAccess(explicitTokens);
    }

    [Fact]
    public async Task UserInfoWithoutAValidTokenIsAnEmptyBearerChallenge()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            foreach (var token in new string?[] { null, "not-a-token" })
            {
                using var request = new HttpRequestMessage(method, ProviderDefaults.UserInfoPath);
                if (token is not null)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                }

                using var response = await host.Client.SendAsync(request, cancellationToken);
                var body = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                TestContext.Current.TestOutputHelper?.WriteLine(
                    $"{method} token={token ?? "(none)"}: {(int)response.StatusCode} WWW-Authenticate: {response.Headers.WwwAuthenticate}; body bytes {body.Length}");
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                Assert.Empty(body);
                var challenge = Assert.Single(response.Headers.WwwAuthenticate);
                Assert.Equal("Bearer", challenge.Scheme);
            }
        }
    }

    /// <summary>
    /// <c>email_verified</c> follows confirmation in the ID token and in UserInfo, and
    /// UserInfo answers GET and POST alike for a valid header token.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UserInfoAssertsEmailVerifiedFromConfirmation(bool confirmed)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var email = confirmed ? "confirmed@example.test" : "unconfirmed@example.test";
        _session.UserId = await ProviderFlowTestSupport.CreateUserAsync(
            fixture, email, cancellationToken, confirmed: confirmed);

        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            host.Client,
            ProviderAuthorizationRequest.ForDocumentationClient(),
            cancellationToken);
        Assert.Equal(confirmed, ProviderFlowTestSupport.DecodePayload(tokens.IdToken!).GetProperty("email_verified").GetBoolean());

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Post })
        {
            using var request = new HttpRequestMessage(method, ProviderDefaults.UserInfoPath);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
            if (method == HttpMethod.Post)
            {
                request.Content = new FormUrlEncodedContent([]);
            }

            using var response = await host.Client.SendAsync(request, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{method} UserInfo returned {(int)response.StatusCode}: {body}");
            var userInfo = JsonElement.Parse(body);
            Assert.Equal(_session.UserId.ToString(), userInfo.GetProperty("sub").GetString());
            Assert.Equal(email, userInfo.GetProperty("email").GetString());
            Assert.Equal(confirmed, userInfo.GetProperty("email_verified").GetBoolean());
            Assert.Equal(email, userInfo.GetProperty("preferred_username").GetString());
        }
    }

    [Fact]
    public async Task TheAppTimeProviderDrivesTokenLifetimes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        _session.UserId = await ProviderFlowTestSupport.CreateUserAsync(fixture, "clock@example.test", cancellationToken);

        // A code older than 60 seconds is refused.
        var late = ProviderAuthorizationRequest.ForDocumentationClient();
        var code = await ProviderFlowTestSupport.AuthorizeAsync(host.Client, late, cancellationToken);
        _clock.Offset += TimeSpan.FromSeconds(61);
        using (var redeemed = await ProviderFlowTestSupport.RedeemCodeAsync(host.Client, late, code, cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, redeemed.StatusCode);
        }

        // Access tokens live one hour on the shifted clock.
        var tokens = await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            host.Client,
            ProviderAuthorizationRequest.ForDocumentationClient(),
            cancellationToken);
        var access = ProviderFlowTestSupport.DecodePayload(tokens.AccessToken);
        Assert.Equal(3600, access.GetProperty("exp").GetInt64() - access.GetProperty("iat").GetInt64());
        Assert.InRange(
            access.GetProperty("iat").GetInt64(),
            _clock.GetUtcNow().AddSeconds(-30).ToUnixTimeSeconds(),
            _clock.GetUtcNow().ToUnixTimeSeconds());
        Assert.Equal(HttpStatusCode.OK, await UserInfoStatusAsync(host.Client, tokens.AccessToken, cancellationToken));
        _clock.Offset += TimeSpan.FromMinutes(61);
        Assert.Equal(HttpStatusCode.Unauthorized, await UserInfoStatusAsync(host.Client, tokens.AccessToken, cancellationToken));

        // Refresh tokens expire 14 days after issue, rotation notwithstanding.
        _clock.Offset += TimeSpan.FromDays(14);
        using var expired = await ProviderFlowTestSupport.RefreshAsync(
            host.Client,
            ProviderFlowTestSupport.DocumentationClientId,
            tokens.RefreshToken!,
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
    }

    [Fact]
    public async Task AuthorizationEndpointsRefusePost()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var request = ProviderAuthorizationRequest.ForDocumentationClient();
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(new Uri("http://x" + request.ToUri()).Query);

        foreach (var path in new[] { ProviderDefaults.AuthorizationPath, ProviderDefaults.AuthorizationAliasPath })
        {
            using var response = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                path,
                query.ToDictionary(static entry => entry.Key, static entry => (string?)entry.Value.ToString()),
                cancellationToken);
            TestContext.Current.TestOutputHelper?.WriteLine($"POST {path}: {(int)response.StatusCode}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(response.Headers.Location);
        }
    }

    [Fact]
    public async Task TheTokenLimitRefusesBeforeOpenIddictValidatesTheRequest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(
            cancellationToken,
            new Dictionary<string, string?> { ["Identity:RateLimits:TokenRequestsPerMinute"] = "2" });

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var response = await ProviderFlowTestSupport.PostFormAsync(
                host.Client,
                ProviderDefaults.TokenPath,
                new Dictionary<string, string?>
                {
                    [Parameters.GrantType] = GrantTypes.AuthorizationCode,
                    [Parameters.ClientId] = "unknown-client",
                    [Parameters.Code] = "not-a-code",
                    [Parameters.CodeVerifier] = "not-a-verifier"
                },
                cancellationToken);
            statuses.Add(response.StatusCode);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Assert.NotNull(response.Headers.RetryAfter);
                Assert.Equal(
                    """{"error":"temporarily_unavailable","error_description":"Too many token requests. Try again later."}""",
                    await response.Content.ReadAsStringAsync(cancellationToken));
                await AssertProtocolErrorAsync(response, HttpStatusCode.TooManyRequests, "temporarily_unavailable", cancellationToken);
            }
            else
            {
                // Under the limit, OpenIddict itself refuses the unknown client in the same format.
                await AssertProtocolErrorAsync(response, HttpStatusCode.Unauthorized, Errors.InvalidClient, cancellationToken);
            }
        }

        Assert.Equal([HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests], statuses);
    }

    private static async Task<HttpStatusCode> UserInfoStatusAsync(HttpClient client, string accessToken, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ProviderDefaults.UserInfoPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await client.SendAsync(request, cancellationToken);
        return response.StatusCode;
    }

    /// <summary>
    /// A token-endpoint protocol error: the OAuth <c>error</c> and a non-empty
    /// <c>error_description</c> as JSON, never Problem Details, with no-store caching.
    /// </summary>
    internal static async Task AssertProtocolErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string error,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("no-cache", response.Headers.Pragma.ToString(), StringComparison.Ordinal);
        var document = JsonElement.Parse(body);
        Assert.Equal(error, document.GetProperty(Parameters.Error).GetString());
        Assert.False(string.IsNullOrWhiteSpace(document.GetProperty(Parameters.ErrorDescription).GetString()));
        Assert.False(document.TryGetProperty("type", out _));
        Assert.False(document.TryGetProperty("traceId", out _));
    }

    private static void AssertNoOfflineAccess(ProviderTokens tokens)
    {
        if (tokens.Scope is { } scope)
        {
            Assert.DoesNotContain(Scopes.OfflineAccess, scope.Split(' '));
        }

        var access = ProviderFlowTestSupport.DecodePayload(tokens.AccessToken);
        var claim = access.GetProperty("scope");
        var values = claim.ValueKind == JsonValueKind.Array
            ? claim.EnumerateArray().Select(static value => value.GetString()!).ToArray()
            : claim.GetString()!.Split(' ');
        Assert.NotEmpty(values);
        Assert.DoesNotContain(Scopes.OfflineAccess, values);
    }

    private static string[] Strings(JsonElement document, string name)
    {
        return [.. document.GetProperty(name).EnumerateArray().Select(static value => value.GetString()!)];
    }

    private async Task<ProviderHost> StartAsync(
        CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string?>? settings = null)
    {
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await ProviderFlowTestSupport.RegisterDocumentationClientAsync(fixture, cancellationToken);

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
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<TimeProvider>(_clock);
                    ProviderFlowTestSupport.UseStubAuthorization(services, _session);
                });
            });
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new ProviderHost(factory, client);
    }

    private sealed class ProviderHost(TargetWebApplicationFactory factory, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }
}
