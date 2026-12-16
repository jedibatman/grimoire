using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.IntegrationTests.Accounts.Provider;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The bearer policies and the <c>/api/v1</c> envelopes and
/// their security cases: every envelope, scope independence,
/// scheme crossing, an ID token as a bearer, deleted-user, post-password-replacement, and
/// demoted-administrator tokens, and the fallback policy and current-user contract on an
/// endpoint without a policy. Tokens come from a real PKCE flow through the provider in
/// the real composition root against PostgreSQL 16; the endpoints are
/// <see cref="BearerPolicyProbes"/>.
/// </summary>
[Collection(AccountsPostgreSqlTestGroup.Name)]
public sealed class BearerPolicyTests(PostgreSqlFixture fixture)
{
    private const string PasswordPath = "/app-api/account/password";

    private readonly StubAuthorizationSession _session = new();
    private readonly CapturingAccountMailer _mailer = new();

    [Fact]
    public async Task EveryFailureIsWrittenAsTheBaselineEnvelope()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "envelope.reader@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, ApiScopes.CardsRead, cancellationToken);

        // 401: no token, a malformed token, and a well-formed token from no issuer at all.
        foreach (var bearer in new string?[] { null, "not-a-token", ForgedJwt() })
        {
            using var response = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, bearer);
            await AssertInvalidTokenAsync(response, cancellationToken);
        }

        // Scope 403: the challenge, the detail, and exactly the missing scope.
        using (var response = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CatalogRead), cancellationToken, tokens.AccessToken))
        {
            await AssertEnvelopeAsync(
                response,
                HttpStatusCode.Forbidden,
                PublicApiFailures.InsufficientScopeDetail,
                PublicApiFailures.InsufficientScopeChallenge,
                [ApiScopes.CatalogRead],
                cancellationToken);
        }

        // Administrator 403: the detail and no challenge.
        using (var response = await host.GetAsync(BearerPolicyProbes.Administrator, cancellationToken, tokens.AccessToken))
        {
            await AssertEnvelopeAsync(
                response,
                HttpStatusCode.Forbidden,
                PublicApiFailures.AdministratorRequiredDetail,
                challenge: null,
                requiredScopes: null,
                cancellationToken);
        }

        // Any other 403 (a missing product capability) is the generic envelope.
        using (var response = await host.GetAsync(BearerPolicyProbes.Analytics, cancellationToken, tokens.AccessToken))
        {
            await AssertEnvelopeAsync(
                response,
                HttpStatusCode.Forbidden,
                PublicApiFailures.ForbiddenDetail,
                challenge: null,
                requiredScopes: null,
                cancellationToken);
        }

        // A session-only policy on /api/v1 is never satisfied by a valid bearer token.
        using (var response = await host.GetAsync(BearerPolicyProbes.SessionPolicyOnPublicApi, cancellationToken, tokens.AccessToken))
        {
            await AssertInvalidTokenAsync(response, cancellationToken);
        }

        // The success path, for contrast: the current-user contract resolves the bearer's user.
        using (var response = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, tokens.AccessToken))
        {
            await AssertCurrentUserAsync(response, reader, isAdministrator: false, cancellationToken);
        }
    }

    /// <summary>
    /// An <c>/api/v1</c> endpoint that declares neither a policy nor anonymous access is
    /// denied by the deny-all fallback policy to every caller, with the <c>/api/v1</c>
    /// envelope: <c>401</c> <c>invalid_token</c> without a valid token and the generic
    /// <c>403</c> with one. The endpoint never runs, so it never reaches the current-user
    /// contract, which refuses on such an endpoint on its own
    /// (<see cref="AccountHttpBoundaryTests.CurrentUserAccessorRefusesWithoutAnAccountsPolicyOrSession"/>).
    /// </summary>
    [Fact]
    public async Task AnEndpointWithoutAPolicyIsDeniedByTheFallbackAndTheContractRefusesOnIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "fallback.reader@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, ApiScopes.CardsRead, cancellationToken);

        using (var anonymous = await host.GetAsync(BearerPolicyProbes.NoPolicy, cancellationToken))
        {
            await AssertInvalidTokenAsync(anonymous, cancellationToken);
        }

        // A valid bearer authenticates and still is refused: the fallback denies, it does
        // not merely require an authenticated user.
        using (var scoped = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, tokens.AccessToken))
        {
            await AssertCurrentUserAsync(scoped, reader, isAdministrator: false, cancellationToken);
        }

        using var authenticated = await host.GetAsync(BearerPolicyProbes.NoPolicy, cancellationToken, tokens.AccessToken);
        await AssertEnvelopeAsync(
            authenticated,
            HttpStatusCode.Forbidden,
            PublicApiFailures.ForbiddenDetail,
            challenge: null,
            requiredScopes: null,
            cancellationToken);
        Assert.DoesNotContain(BearerPolicyProbes.ContractRefused, await authenticated.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
    }

    /// <summary>
    /// The same on <c>/app-api</c>: a policyless endpoint answers the session scheme's
    /// redacted <c>401</c> without a session and its <c>403</c> with a valid one, and the
    /// endpoint never runs.
    /// </summary>
    [Fact]
    public async Task AnAppApiEndpointWithoutAPolicyIsDeniedToASignedInSession()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = new AccountBrowser(host.Client);
        var userId = await browser.SignInAsync(_mailer, "fallback.session@example.test", cancellationToken);
        var cookie = browser.SessionCookie!;

        using (var anonymous = await host.GetAsync(BearerPolicyProbes.AppApiNoPolicy, cancellationToken))
        {
            await AssertSessionProblemAsync(anonymous, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", cancellationToken);
        }

        // The same cookie is a valid session: a declared policy accepts it.
        using (var declared = await host.GetAsync(BearerPolicyProbes.AppApiAuthenticated, cancellationToken, cookie: cookie))
        {
            await AssertCurrentUserAsync(declared, userId, isAdministrator: false, cancellationToken);
        }

        using var authenticated = await host.GetAsync(BearerPolicyProbes.AppApiNoPolicy, cancellationToken, cookie: cookie);
        await AssertSessionProblemAsync(authenticated, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden", cancellationToken);
    }

    /// <summary>
    /// An endpoint that declares bare <c>.RequireAuthorization()</c> names no Accounts
    /// policy, so only the default policy applies, and the default policy denies too: a
    /// signed-in session on <c>/app-api</c> and a valid bearer on <c>/api/v1</c> are both
    /// forbidden, and the endpoint never runs.
    /// </summary>
    [Fact]
    public async Task AnEndpointWithBareRequireAuthorizationIsDeniedToAnAuthenticatedCaller()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = new AccountBrowser(host.Client);
        await browser.SignInAsync(_mailer, "default.session@example.test", cancellationToken);
        var cookie = browser.SessionCookie!;
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "default.reader@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, ApiScopes.CardsRead, cancellationToken);

        using (var anonymous = await host.GetAsync(BearerPolicyProbes.AppApiDefaultPolicy, cancellationToken))
        {
            await AssertSessionProblemAsync(anonymous, HttpStatusCode.Unauthorized, "urn:grimoire:problem:unauthenticated", cancellationToken);
        }

        using (var session = await host.GetAsync(BearerPolicyProbes.AppApiDefaultPolicy, cancellationToken, cookie: cookie))
        {
            await AssertSessionProblemAsync(session, HttpStatusCode.Forbidden, "urn:grimoire:problem:forbidden", cancellationToken);
        }

        using (var anonymous = await host.GetAsync(BearerPolicyProbes.DefaultPolicy, cancellationToken))
        {
            await AssertInvalidTokenAsync(anonymous, cancellationToken);
        }

        using var bearer = await host.GetAsync(BearerPolicyProbes.DefaultPolicy, cancellationToken, tokens.AccessToken);
        await AssertEnvelopeAsync(
            bearer,
            HttpStatusCode.Forbidden,
            PublicApiFailures.ForbiddenDetail,
            challenge: null,
            requiredScopes: null,
            cancellationToken);
        Assert.DoesNotContain(BearerPolicyProbes.ContractRefused, await bearer.Content.ReadAsStringAsync(cancellationToken), StringComparison.Ordinal);
    }

    private static async Task AssertSessionProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string type,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(type, JsonElement.Parse(body).GetProperty("type").GetString());
        Assert.DoesNotContain(BearerPolicyProbes.ContractRefused, body, StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// A token granting one scope satisfies that scope's policy and no other, for each of
    /// the seven scopes; each refusal names only the probed scope.
    /// </summary>
    [Fact]
    public async Task EachScopeAuthorizesOnlyItsOwnPolicy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.Equal(ApiScopes.All.Select(AccountsPolicies.ForApiScope), AccountsPolicies.ApiScopePolicies);
        Assert.Subset(AccountsPolicies.All.ToHashSet(StringComparer.Ordinal), AccountsPolicies.ApiScopePolicies.ToHashSet(StringComparer.Ordinal));
        await using var host = await StartAsync(cancellationToken);

        // An administrator, so catalog:admin is granted rather than filtered.
        var administrator = await ProviderFlowTestSupport.CreateUserAsync(
            fixture, "scopes.admin@example.test", cancellationToken, administrator: true);

        foreach (var granted in ApiScopes.All)
        {
            var tokens = await IssueAsync(host, administrator, granted, cancellationToken);
            var claim = ProviderFlowTestSupport.DecodePayload(tokens.AccessToken).GetProperty("scope");
            Assert.Equal(granted, claim.ValueKind == JsonValueKind.Array ? Assert.Single(claim.EnumerateArray()).GetString() : claim.GetString());

            foreach (var probed in ApiScopes.All)
            {
                using var response = await host.GetAsync(BearerPolicyProbes.ApiScope(probed), cancellationToken, tokens.AccessToken);
                if (probed == granted)
                {
                    await AssertCurrentUserAsync(response, administrator, isAdministrator: true, cancellationToken);
                }
                else
                {
                    await AssertEnvelopeAsync(
                        response,
                        HttpStatusCode.Forbidden,
                        PublicApiFailures.InsufficientScopeDetail,
                        PublicApiFailures.InsufficientScopeChallenge,
                        [probed],
                        cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// A bearer token never authorizes <c>/app-api</c> or creates a session, and a valid
    /// session cookie never authorizes <c>/api/v1</c>; each is accepted on its own side.
    /// </summary>
    [Fact]
    public async Task BearerTokensAndSessionCookiesNeverCrossSchemes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        var browser = new AccountBrowser(host.Client);
        var userId = await browser.SignInAsync(_mailer, "crossing@example.test", cancellationToken);
        await fixture.ExecuteAdminAsync(
            $"UPDATE public.users SET is_admin = true WHERE id = '{userId}'", cancellationToken);
        var tokens = await IssueAsync(host, userId, string.Join(' ', ApiScopes.All), cancellationToken);
        var cookie = browser.SessionCookie!;

        // A bearer token on /app-api: the session policies answer the redacted 401 and
        // set no cookie, and a scope policy misplaced on /app-api still refuses.
        foreach (var path in new[] { BearerPolicyProbes.AppApiAuthenticated, BearerPolicyProbes.AppApiAdministrator })
        {
            using var response = await host.GetAsync(path, cancellationToken, tokens.AccessToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.False(response.Headers.Contains("Set-Cookie"), path);
        }

        using (var misplaced = await host.GetAsync(BearerPolicyProbes.AppApiScope, cancellationToken, tokens.AccessToken))
        {
            Assert.NotEqual(HttpStatusCode.OK, misplaced.StatusCode);
            Assert.False(misplaced.Headers.Contains("Set-Cookie"));
        }

        // The same token is accepted on /api/v1 and sets no cookie there either.
        using (var accepted = await host.GetAsync(BearerPolicyProbes.CatalogAdministrator, cancellationToken, tokens.AccessToken))
        {
            Assert.False(accepted.Headers.Contains("Set-Cookie"));
            await AssertCurrentUserAsync(accepted, userId, isAdministrator: true, cancellationToken);
        }

        // A valid session cookie on /api/v1 is the 401 envelope on every bearer path.
        foreach (var path in new[]
                 {
                     BearerPolicyProbes.ApiScope(ApiScopes.CardsRead),
                     BearerPolicyProbes.CatalogAdministrator,
                     BearerPolicyProbes.Administrator,
                     BearerPolicyProbes.SessionPolicyOnPublicApi,
                     BearerPolicyProbes.NoPolicy,
                     "/api/v1/cards",
                     $"/api/v1/cards/{Guid.NewGuid():D}",
                     "/api/v1/collection/export/grimoire-backup"
                 })
        {
            using var response = await host.GetAsync(path, cancellationToken, cookie: cookie);
            await AssertInvalidTokenAsync(response, cancellationToken);
        }

        // The same cookie is accepted on /app-api.
        foreach (var path in new[] { BearerPolicyProbes.AppApiAuthenticated, BearerPolicyProbes.AppApiAdministrator })
        {
            using var response = await host.GetAsync(path, cancellationToken, cookie: cookie);
            await AssertCurrentUserAsync(response, userId, isAdministrator: true, cancellationToken);
        }
    }

    [Fact]
    public async Task AnIdTokenPresentedAsABearerIsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "id.token@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, "openid profile email cards:read", cancellationToken);
        Assert.NotNull(tokens.IdToken);

        foreach (var path in new[] { BearerPolicyProbes.ApiScope(ApiScopes.OpenId), BearerPolicyProbes.ApiScope(ApiScopes.CardsRead) })
        {
            using var response = await host.GetAsync(path, cancellationToken, tokens.IdToken);
            await AssertInvalidTokenAsync(response, cancellationToken);
        }
    }

    [Fact]
    public async Task ADeletedUsersTokenIsUnauthenticated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "deleted@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, ApiScopes.CardsRead, cancellationToken);

        using (var before = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, tokens.AccessToken))
        {
            await AssertCurrentUserAsync(before, reader, isAdministrator: false, cancellationToken);
        }

        await fixture.ExecuteAdminAsync($"DELETE FROM public.users WHERE id = '{reader}'", cancellationToken);

        // Unauthenticated, not forbidden: the scope still holds, the user does not.
        foreach (var path in new[]
                 {
                     BearerPolicyProbes.ApiScope(ApiScopes.CardsRead),
                     BearerPolicyProbes.ApiScope(ApiScopes.CatalogRead),
                     BearerPolicyProbes.Administrator,
                     "/api/v1/cards",
                     $"/api/v1/cards/{Guid.NewGuid():D}",
                     "/api/v1/collection/export/grimoire-backup"
                 })
        {
            using var response = await host.GetAsync(path, cancellationToken, tokens.AccessToken);
            await AssertInvalidTokenAsync(response, cancellationToken);
        }
    }

    /// <summary>
    /// Password replacement revokes the user's tokens through the Accounts revocation
    /// contract, and token-entry validation then refuses the old token.
    /// </summary>
    [Fact]
    public async Task ATokenIssuedBeforePasswordReplacementIsUnauthenticated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var browser = new AccountBrowser(host.Client);
        var userId = await browser.SignInAsync(_mailer, "replaced@example.test", cancellationToken);
        var tokens = await IssueAsync(host, userId, ApiScopes.CardsRead, cancellationToken);

        using (var before = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, tokens.AccessToken))
        {
            await AssertCurrentUserAsync(before, userId, isAdministrator: false, cancellationToken);
        }

        const string replacement = "a brand new bearer-era passphrase";
        using (var replaced = await browser.PostJsonAsync(
                   PasswordPath,
                   new { password = replacement, passwordConfirmation = replacement },
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, replaced.StatusCode);
        }

        using var after = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CardsRead), cancellationToken, tokens.AccessToken);
        await AssertInvalidTokenAsync(after, cancellationToken);
    }

    /// <summary>
    /// Administrator status is read from the user row on every request: a token carrying
    /// <c>catalog:admin</c> keeps its scope after demotion, but the administrator policy
    /// refuses with the administrator envelope.
    /// </summary>
    [Fact]
    public async Task ADemotedAdministratorIsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var administrator = await ProviderFlowTestSupport.CreateUserAsync(
            fixture, "demoted@example.test", cancellationToken, administrator: true);
        var tokens = await IssueAsync(host, administrator, ApiScopes.CatalogAdmin, cancellationToken);

        foreach (var path in new[] { BearerPolicyProbes.CatalogAdministrator, BearerPolicyProbes.Administrator })
        {
            using var response = await host.GetAsync(path, cancellationToken, tokens.AccessToken);
            await AssertCurrentUserAsync(response, administrator, isAdministrator: true, cancellationToken);
        }

        await fixture.ExecuteAdminAsync(
            $"UPDATE public.users SET is_admin = false WHERE id = '{administrator}'", cancellationToken);

        foreach (var path in new[] { BearerPolicyProbes.CatalogAdministrator, BearerPolicyProbes.Administrator })
        {
            using var response = await host.GetAsync(path, cancellationToken, tokens.AccessToken);
            await AssertEnvelopeAsync(
                response,
                HttpStatusCode.Forbidden,
                PublicApiFailures.AdministratorRequiredDetail,
                challenge: null,
                requiredScopes: null,
                cancellationToken);
        }

        // The scope itself is the token's, not a role: the scope-only policy still passes.
        using var scoped = await host.GetAsync(BearerPolicyProbes.ApiScope(ApiScopes.CatalogAdmin), cancellationToken, tokens.AccessToken);
        await AssertCurrentUserAsync(scoped, administrator, isAdministrator: false, cancellationToken);
    }

    /// <summary>
    /// An explicitly anonymous <c>/api/v1</c> endpoint never examines a bearer token: the
    /// boundary fallback answers its exact <c>404</c> envelope, and an anonymous probe
    /// answers <c>200</c>, for no token, garbage, a forged JWT, an ID token, and a valid
    /// access token alike, and never a <c>500</c>.
    /// </summary>
    [Fact]
    public async Task AnyTokenOnAnAnonymousPublicApiEndpointIsIgnored()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var reader = await ProviderFlowTestSupport.CreateUserAsync(fixture, "anonymous.endpoint@example.test", cancellationToken);
        var tokens = await IssueAsync(host, reader, "openid cards:read", cancellationToken);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Patch })
        {
            foreach (var bearer in new[] { null, "not-a-token", ForgedJwt(), tokens.IdToken, tokens.AccessToken })
            {
                using (var fallback = await host.SendAsync(method, "/api/v1/no-such-operation", cancellationToken, bearer))
                {
                    await AssertPublicApiNotFoundAsync(fallback, cancellationToken);
                }

                using var probe = await host.SendAsync(method, BearerPolicyProbes.Anonymous, cancellationToken, bearer);
                await AssertAnonymousProbeAsync(probe, cancellationToken);
            }
        }
    }

    internal static async Task AssertPublicApiNotFoundAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"Expected 404, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"errors":{"detail":"Not Found"}}""", body);
        Assert.Empty(response.Headers.WwwAuthenticate);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    internal static async Task AssertAnonymousProbeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {body}");
        Assert.Equal(BearerPolicyProbes.AnonymousAnswer, body);
        Assert.Empty(response.Headers.WwwAuthenticate);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    private async Task<ProviderTokens> IssueAsync(BearerHost host, Guid userId, string scope, CancellationToken cancellationToken)
    {
        _session.UserId = userId;
        return await ProviderFlowTestSupport.RunAuthorizationCodeFlowAsync(
            host.Client,
            ProviderAuthorizationRequest.ForDocumentationClient(scope),
            cancellationToken);
    }

    private static Task AssertInvalidTokenAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        return AssertEnvelopeAsync(
            response,
            HttpStatusCode.Unauthorized,
            PublicApiFailures.InvalidTokenDetail,
            PublicApiFailures.InvalidTokenChallenge,
            requiredScopes: null,
            cancellationToken);
    }

    /// <summary>The exact envelope: <c>{"errors":{"detail":...}}</c>, plus <c>required_scopes</c> for a scope refusal.</summary>
    private static async Task AssertEnvelopeAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string detail,
        string? challenge,
        string[]? requiredScopes,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        if (challenge is null)
        {
            Assert.Empty(response.Headers.WwwAuthenticate);
        }
        else
        {
            Assert.Equal(challenge, Assert.Single(response.Headers.GetValues("WWW-Authenticate")));
        }

        var root = JsonElement.Parse(body);
        Assert.Equal(["errors"], root.EnumerateObject().Select(static member => member.Name));
        var errors = root.GetProperty("errors");
        Assert.Equal(detail, errors.GetProperty("detail").GetString());
        if (requiredScopes is null)
        {
            Assert.Equal(["detail"], errors.EnumerateObject().Select(static member => member.Name));
        }
        else
        {
            Assert.Equal(["detail", "required_scopes"], errors.EnumerateObject().Select(static member => member.Name));
            Assert.Equal(requiredScopes, errors.GetProperty("required_scopes").EnumerateArray().Select(static scope => scope.GetString()!));
        }
    }

    private static async Task AssertCurrentUserAsync(
        HttpResponseMessage response,
        Guid userId,
        bool isAdministrator,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected 200, got {(int)response.StatusCode}: {body}");
        var user = JsonElement.Parse(body);
        Assert.Equal(userId, user.GetProperty("userId").GetGuid());
        Assert.Equal(isAdministrator, user.GetProperty("isAdministrator").GetBoolean());
    }

    /// <summary>An unsigned token shaped like an access token, naming an existing-looking subject.</summary>
    internal static string ForgedJwt()
    {
        static string Encode(string json) => Microsoft.AspNetCore.WebUtilities.Base64UrlTextEncoder.Encode(System.Text.Encoding.UTF8.GetBytes(json));

        return Encode("""{"alg":"none","typ":"at+jwt"}""") + "." +
               Encode($$"""{"iss":"{{ProviderFlowTestSupport.Issuer}}/","sub":"{{Guid.NewGuid()}}","scope":"cards:read","exp":4102444800}""") + ".";
    }

    private async Task<BearerHost> StartAsync(CancellationToken cancellationToken)
    {
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await ProviderFlowTestSupport.RegisterDocumentationClientAsync(fixture, cancellationToken);

        var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            builder =>
            {
                builder.UseEnvironment(Environments.Development);
                builder.ConfigureTestServices(services =>
                {
                    services.AddSingleton<Features.Accounts.Internal.Mail.IAccountMailer>(_mailer);
                    ProviderFlowTestSupport.UseStubAuthorization(services, _session);
                });
            });
        factory.StartupFilters.Add(new BearerPolicyProbes());
        var client = factory.CreateRawClient();
        await AccountTestHosts.WaitUntilReadyAsync(client, cancellationToken);
        return new BearerHost(factory, client);
    }

    private sealed class BearerHost(GrimoireWebApplicationFactory factory, HttpClient client) : IAsyncDisposable
    {
        public HttpClient Client { get; } = client;

        public Task<HttpResponseMessage> GetAsync(
            string path,
            CancellationToken cancellationToken,
            string? bearer = null,
            string? cookie = null)
        {
            return SendAsync(HttpMethod.Get, path, cancellationToken, bearer, cookie);
        }

        public async Task<HttpResponseMessage> SendAsync(
            HttpMethod method,
            string path,
            CancellationToken cancellationToken,
            string? bearer = null,
            string? cookie = null)
        {
            using var request = new HttpRequestMessage(method, path);
            if (method != HttpMethod.Get && method != HttpMethod.Delete)
            {
                request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            }

            if (bearer is not null)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            }

            if (cookie is not null)
            {
                request.Headers.Add("Cookie", $"{AccountTestHosts.SessionCookie}={cookie}");
            }

            return await Client.SendAsync(request, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }
}

/// <summary>
/// The same guarantee without any database: a host whose gate is held open over an
/// unreachable platform database, where any token-store lookup would fail. An anonymous
/// <c>/api/v1</c> endpoint never performs one, so an invalid token still gets the
/// endpoint's own answer rather than a <c>500</c>.
/// </summary>
public sealed class BearerPolicyAnonymousEndpointTests
{
    [Theory]
    [InlineData("GET")]
    [InlineData("PATCH")]
    public async Task AnInvalidTokenOnAnAnonymousPublicApiEndpointNeedsNoTokenStore(string method)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = GrimoireWebApplicationFactory.Unreachable(configure: static builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureTestServices(static services =>
                AccountTestHosts.AddInMemorySessions(services, new InMemoryBrowserSessionStore()));
        });
        factory.StartupFilters.Add(new BearerPolicyProbes());
        using var client = factory.CreateRawClient();

        foreach (var bearer in new[] { "not-a-token", BearerPolicyTests.ForgedJwt() })
        {
            using (var fallback = await SendAsync(client, method, "/api/v1/no-such-operation", bearer, cancellationToken))
            {
                await BearerPolicyTests.AssertPublicApiNotFoundAsync(fallback, cancellationToken);
            }

            using var probe = await SendAsync(client, method, BearerPolicyProbes.Anonymous, bearer, cancellationToken);
            await BearerPolicyTests.AssertAnonymousProbeAsync(probe, cancellationToken);
        }
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string method,
        string path,
        string bearer,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (method != "GET")
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        return await client.SendAsync(request, cancellationToken);
    }
}
