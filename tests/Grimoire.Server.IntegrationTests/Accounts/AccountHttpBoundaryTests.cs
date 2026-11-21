using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Http;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.OpenApi;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Logging;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The account HTTP boundary through the real composition root with no platform
/// database: the route table and policies, host filtering, the closed-gate answers,
/// request protection that runs before any database work, startup guards, and the
/// removed bootstrap principal. PostgreSQL-backed flows live in
/// <see cref="AccountSessionPostgreSqlTests"/>.
/// </summary>
public sealed class AccountHttpBoundaryTests
{
    private const string ProblemJson = "application/problem+json";
    private const string SessionPath = "/app-api/account/session";
    private const string AntiforgeryPath = "/app-api/account/antiforgery";
    private const string AccessPath = "/app-api/account/access-requests";
    private const string ConsumePath = "/app-api/account/magic-links/consume";
    private const string CatalogPath = "/app-api/catalog/mtg/cards";

    /// <summary>The seven Decision 5 expected-user exemptions.</summary>
    private static readonly string[] DecisionFiveExemptions =
    [
        "POST /app-api/account/access-requests",
        "POST /app-api/account/password-sessions",
        "POST /app-api/account/magic-links/consume",
        "POST /app-api/account/external-approvals/consume",
        "POST /app-api/account/email-changes/consume",
        "POST /app-api/account/external-approvals/preview",
        "DELETE /app-api/account/session"
    ];

    /// <summary>The Decision 13 anonymous <c>/app-api</c> endpoints that exist in this slice.</summary>
    private static readonly string[] AnonymousAppApiEndpoints =
    [
        "* /app-api/{**path}",
        "DELETE /app-api/account/session",
        "GET /app-api/account/antiforgery",
        "GET /app-api/account/session",
        "POST /app-api/account/access-requests",
        "POST /app-api/account/external-approvals/consume",
        "POST /app-api/account/external-approvals/preview",
        "POST /app-api/account/magic-links/consume",
        "POST /app-api/account/password-sessions"
    ];

    /// <summary>
    /// The anonymous <c>/api</c> endpoints: the two boundary fallbacks, the public health
    /// check, the committed public document, and the documentation page with its callback
    /// and guard script. Every <c>/api/v1</c> operation is scoped.
    /// </summary>
    private static readonly string[] AnonymousPublicApiEndpoints =
    [
        "* /api/v1/{**path}",
        "* /api/{**path}",
        "GET /api/docs/oauth2-redirect",
        "GET /api/docs/oauth2-redirect-guard.js",
        "GET /api/docs/{**path}",
        "GET /api/health",
        "GET /api/openapi",
        "HEAD /api/docs/oauth2-redirect",
        "HEAD /api/docs/oauth2-redirect-guard.js",
        "HEAD /api/docs/{**path}"
    ];

    [Fact]
    public void RouteTableDeclaresAPolicyOrAnonymousAndProtectsEveryUnsafeFeatureEndpoint()
    {
        using var factory = CreateFactory(open: false);
        AssertRouteTable(AppApiEndpoints(factory));
    }

    /// <summary>
    /// Every endpoint the application maps, on any path (the shell fallback, health, the
    /// mail preview, sign-in, the provider's pass-through endpoints and protocol fallbacks,
    /// and the boundary fallbacks), declares an Accounts policy or anonymous access, so the
    /// deny-all fallback policy reaches none of them.
    /// </summary>
    [Fact]
    public void EveryMappedEndpointDeclaresAnAccountsPolicyOrAnonymousAccess()
    {
        using var factory = CreateFactory(open: false);
        var endpoints = AllEndpoints(factory);

        Assert.Contains(endpoints, static endpoint => endpoint.Name == "GET /dev/mailbox");
        Assert.Contains(endpoints, static endpoint => endpoint.Name == "GET /health/live");
        Assert.Contains(endpoints, static endpoint => endpoint.Name == "POST /oauth/token");
        AssertEveryEndpointDeclaresAccess(endpoints);
    }

    /// <summary>
    /// The route-table checks fail when an endpoint declares neither an Accounts policy nor
    /// anonymous access: the real route table plus one synthetic endpoint, on
    /// <c>/app-api</c>, on <c>/api/v1</c>, and on any other path, that declares nothing,
    /// bare <c>.RequireAuthorization()</c>, or an inline policy. Only a named Accounts policy
    /// counts: the deny-all default policy covers bare authorize metadata, but an inline
    /// policy replaces the default policy, so only these checks catch it.
    /// </summary>
    [Theory]
    [MemberData(nameof(UndeclaredEndpoints))]
    public void TheRouteTableChecksFailOnAPolicylessEndpoint(string pattern, string declaration)
    {
        using var factory = CreateFactory(open: false);
        var synthetic = CreateSyntheticEndpoint(pattern, declaration);
        var name = $"GET {pattern}";
        var expected = $"{name} declares neither an Accounts policy nor anonymous access.";

        var everywhere = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertEveryEndpointDeclaresAccess([.. AllEndpoints(factory), (name, synthetic)]));
        Assert.Contains(expected, everywhere.Message, StringComparison.Ordinal);

        if (!pattern.StartsWith("/app-api", StringComparison.Ordinal) && !pattern.StartsWith("/api/v1", StringComparison.Ordinal))
        {
            return;
        }

        var routeTable = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
            AssertRouteTable([.. AppApiEndpoints(factory), (name, synthetic)]));
        Assert.Contains(expected, routeTable.Message, StringComparison.Ordinal);
    }

    public static TheoryData<string, string> UndeclaredEndpoints()
    {
        var data = new TheoryData<string, string>();
        foreach (var pattern in new[] { "/app-api/__synthetic/no-policy", "/api/v1/__synthetic/no-policy", "/__synthetic/no-policy" })
        {
            foreach (var declaration in new[] { "nothing", "bare", "inline-builder", "inline-policy" })
            {
                data.Add(pattern, declaration);
            }
        }

        return data;
    }

    /// <summary>
    /// Builds a synthetic endpoint through the real endpoint conventions, so its metadata is
    /// exactly what the declaration adds to a mapped endpoint.
    /// </summary>
    private static RouteEndpoint CreateSyntheticEndpoint(string pattern, string declaration)
    {
        var conventions = new SyntheticConventions();
        _ = declaration switch
        {
            "nothing" => conventions,
            "bare" => conventions.RequireAuthorization(),
            "inline-builder" => conventions.RequireAuthorization(static policy => policy.RequireAssertion(static _ => true)),
            "inline-policy" => conventions.RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build()),
            _ => throw new ArgumentOutOfRangeException(nameof(declaration), declaration, null)
        };
        var builder = new RouteEndpointBuilder(
            static _ => Task.CompletedTask,
            Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse(pattern),
            order: 0)
        {
            DisplayName = $"synthetic endpoint ({declaration})"
        };
        builder.Metadata.Add(new HttpMethodMetadata([HttpMethods.Get]));
        foreach (var convention in conventions.Items)
        {
            convention(builder);
        }

        var endpoint = (RouteEndpoint)builder.Build();
        Assert.Equal(declaration != "nothing", endpoint.Metadata.GetMetadata<IAuthorizeData>() is not null);
        Assert.Equal(declaration.StartsWith("inline", StringComparison.Ordinal), endpoint.Metadata.GetMetadata<AuthorizationPolicy>() is not null);
        return endpoint;
    }

    private sealed class SyntheticConventions : IEndpointConventionBuilder
    {
        public List<Action<EndpointBuilder>> Items { get; } = [];

        public void Add(Action<EndpointBuilder> convention) => Items.Add(convention);
    }

    private static void AssertEveryEndpointDeclaresAccess(IReadOnlyList<(string Name, Endpoint Endpoint)> endpoints)
    {
        Assert.NotEmpty(endpoints);
        foreach (var (name, endpoint) in endpoints)
        {
            var allowsAnonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var declaresAccountsPolicy = endpoint.Metadata
                .GetOrderedMetadata<IAuthorizeData>()
                .Any(static data => data.Policy is { } policy && AccountsPolicies.All.Contains(policy));
            Assert.True(allowsAnonymous || declaresAccountsPolicy, $"{name} declares neither an Accounts policy nor anonymous access.");
        }
    }

    private static void AssertRouteTable(IReadOnlyList<(string Name, Endpoint Endpoint)> endpoints)
    {
        Assert.NotEmpty(endpoints);
        var anonymous = new List<string>();
        var publicApiAnonymous = new List<string>();
        var exempt = new List<string>();
        foreach (var (name, endpoint) in endpoints)
        {
            if (IsPublicApi(endpoint))
            {
                AssertPublicApiEndpoint(name, endpoint, publicApiAnonymous);
                continue;
            }

            var allowsAnonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
            var declaresAccountsPolicy = endpoint.Metadata
                .GetOrderedMetadata<IAuthorizeData>()
                .Any(static data => data.Policy is { } policy && AccountsPolicies.All.Contains(policy));
            Assert.True(allowsAnonymous || declaresAccountsPolicy, $"{name} declares neither an Accounts policy nor anonymous access.");
            Assert.DoesNotContain(
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                static data => data.Policy?.StartsWith(AccountsPolicies.ApiScopePrefix, StringComparison.Ordinal) == true);
            if (allowsAnonymous)
            {
                anonymous.Add(name);
            }

            if (endpoint.Metadata.GetMetadata<ExpectedUserExemptionMetadata>() is not null)
            {
                exempt.Add(name);
            }

            var isBoundary = ((RouteEndpoint)endpoint).RoutePattern.RawText == "/app-api/{**path}";
            var hasExpectedUser = endpoint.Metadata.GetMetadata<ExpectedUserProtectionMetadata>() is not null;
            var hasAntiforgery = endpoint.Metadata.GetMetadata<AntiforgeryProtectionMetadata>() is not null;
            if (isBoundary)
            {
                Assert.False(hasExpectedUser, "The boundary fallback must not run the expected-user filter.");
                Assert.False(hasAntiforgery, "The boundary fallback must not run the antiforgery filter.");
            }
            else if (Methods(endpoint).Any(AppApiRequestProtection.IsUnsafe))
            {
                Assert.True(hasExpectedUser, $"{name} lacks the expected-user filter.");
                Assert.True(hasAntiforgery, $"{name} lacks the antiforgery filter.");
            }
        }

        Assert.Equal(AnonymousAppApiEndpoints, anonymous.Order(StringComparer.Ordinal));

        // The only anonymous /api endpoints are the fallbacks, the health check, and the document.
        Assert.Equal(AnonymousPublicApiEndpoints, publicApiAnonymous.Order(StringComparer.Ordinal));

        // Both catalog transports exist and declare their own policy.
        Assert.Contains(endpoints, static endpoint =>
            endpoint.Name == "GET /api/v1/catalog/mtg/cards" &&
            endpoint.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(static data => data.Policy == AccountsPolicies.ForApiScope(ApiScopes.CatalogRead)));
        Assert.Contains(endpoints, static endpoint =>
            endpoint.Name == "GET /app-api/catalog/mtg/filter-options" &&
            endpoint.Endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                .Any(static data => data.Policy == AccountsPolicies.AuthenticatedUser));

        // Exactly the Decision 5 exemptions that exist so far; the rest arrive with their tasks.
        Assert.Subset(DecisionFiveExemptions.ToHashSet(StringComparer.Ordinal), exempt.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(
            DecisionFiveExemptions.Where(name => endpoints.Any(endpoint => endpoint.Name == name)).Order(StringComparer.Ordinal),
            exempt.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The <c>/api/v1/**</c> rules (design Decision 13): every endpoint declares an Accounts
    /// policy or anonymous access; an operation declares at least one <c>ApiScope</c>
    /// policy and never the session-only <c>AuthenticatedUser</c> policy; and no endpoint
    /// carries the browser request protections, which bearer callers never satisfy.
    /// </summary>
    private static void AssertPublicApiEndpoint(string name, Endpoint endpoint, List<string> anonymous)
    {
        var policies = endpoint.Metadata
            .GetOrderedMetadata<IAuthorizeData>()
            .Select(static data => data.Policy)
            .OfType<string>()
            .ToArray();
        var allowsAnonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
        Assert.True(
            allowsAnonymous || policies.Any(AccountsPolicies.All.Contains),
            $"{name} declares neither an Accounts policy nor anonymous access.");
        Assert.DoesNotContain(AccountsPolicies.AuthenticatedUser, policies);
        Assert.Null(endpoint.Metadata.GetMetadata<ExpectedUserProtectionMetadata>());
        Assert.Null(endpoint.Metadata.GetMetadata<AntiforgeryProtectionMetadata>());
        if (allowsAnonymous)
        {
            anonymous.Add(name);
        }
        else
        {
            Assert.True(
                policies.Any(static policy => policy.StartsWith(AccountsPolicies.ApiScopePrefix, StringComparison.Ordinal)),
                $"{name} declares no ApiScope policy.");
        }
    }

    /// <summary>The whole <c>/api</c> space: <c>/api/v1</c> and the anonymous <c>/api</c> endpoints beside it.</summary>
    private static bool IsPublicApi(Endpoint endpoint)
    {
        return ((RouteEndpoint)endpoint).RoutePattern.RawText is { } raw && IsApiPattern(raw);
    }

    private static bool IsApiPattern(string raw)
    {
        return raw.Equals("/api", StringComparison.OrdinalIgnoreCase) ||
               raw.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Every settings endpoint needs the session policy and a ten-minute recency check,
    /// and password replacement a 20-minute one (design Decisions 7 and 8).
    /// </summary>
    [Fact]
    public void SettingsAndPasswordEndpointsDeclareTheirRecencyWindows()
    {
        using var factory = CreateFactory(open: false);
        var endpoints = AppApiEndpoints(factory);
        var expected = new Dictionary<string, TimeSpan>(StringComparer.Ordinal)
        {
            ["GET /app-api/account/settings"] = TimeSpan.FromMinutes(10),
            ["PUT /app-api/account/locale"] = TimeSpan.FromMinutes(10),
            ["POST /app-api/account/email-changes"] = TimeSpan.FromMinutes(10),
            ["POST /app-api/account/email-changes/consume"] = TimeSpan.FromMinutes(10),
            ["DELETE /app-api/account/external-identities/{id:guid}"] = TimeSpan.FromMinutes(10),
            ["POST /app-api/account/password"] = TimeSpan.FromMinutes(20)
        };

        var actual = endpoints
            .Where(static endpoint => endpoint.Endpoint.Metadata
                .GetMetadata<Grimoire.Server.Features.Accounts.Internal.Http.RecentAuthenticationMetadata>() is not null)
            .ToDictionary(
                static endpoint => endpoint.Name,
                static endpoint => endpoint.Endpoint.Metadata
                    .GetMetadata<Grimoire.Server.Features.Accounts.Internal.Http.RecentAuthenticationMetadata>()!.Window,
                StringComparer.Ordinal);

        Assert.Equal(expected.OrderBy(static entry => entry.Key, StringComparer.Ordinal), actual.OrderBy(static entry => entry.Key, StringComparer.Ordinal));
        foreach (var name in expected.Keys)
        {
            var endpoint = endpoints.Single(candidate => candidate.Name == name).Endpoint;
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Contains(
                endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
                static data => data.Policy == AccountsPolicies.AuthenticatedUser);
        }
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public void MailPreviewIsMappedOnlyInDevelopmentAndAnonymous(string environment, bool mapped)
    {
        using var factory = CreateFactory(open: false, environment: environment);
        var mailbox = factory.Services
            .GetRequiredService<EndpointDataSource>()
            .Endpoints
            .OfType<RouteEndpoint>()
            .SingleOrDefault(static endpoint => endpoint.RoutePattern.RawText == "/dev/mailbox");

        Assert.Equal(mapped, mailbox is not null);
        if (mailbox is not null)
        {
            Assert.NotNull(mailbox.Metadata.GetMetadata<IAllowAnonymous>());
        }
    }

    /// <summary>
    /// The fallback policy (no authorize metadata at all) and the default policy (an
    /// authorize marker naming no policy, as bare <c>.RequireAuthorization()</c> or
    /// <c>[Authorize]</c> adds) both deny every caller, authenticated or not. Neither names
    /// a scheme, so the path policy scheme answers: a challenge without a principal, a
    /// forbid with one.
    /// </summary>
    [Fact]
    public async Task FallbackAndDefaultPoliciesDenyEveryCaller()
    {
        using var factory = CreateFactory(open: false);
        var options = factory.Services.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();
        var provider = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

        Assert.Same(options.DefaultPolicy, await provider.GetDefaultPolicyAsync());
        Assert.Same(options.FallbackPolicy, await provider.GetFallbackPolicyAsync());
        foreach (var policy in new[] { Assert.IsType<AuthorizationPolicy>(options.FallbackPolicy), options.DefaultPolicy })
        {
            Assert.Empty(policy.AuthenticationSchemes);
            Assert.DoesNotContain(policy.Requirements, static requirement =>
                requirement is Microsoft.AspNetCore.Authorization.Infrastructure.DenyAnonymousAuthorizationRequirement);
            var anonymous = await authorization.AuthorizeAsync(new ClaimsPrincipal(new ClaimsIdentity()), policy);
            var authenticated = await authorization.AuthorizeAsync(
                new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], AccountSessionDefaults.Scheme)),
                policy);

            Assert.False(anonymous.Succeeded);
            Assert.False(authenticated.Succeeded);
        }

        // Bare authorize metadata combines to the default policy alone.
        var bare = await AuthorizationPolicy.CombineAsync(provider, [new AuthorizeAttribute()], []);
        Assert.NotNull(bare);
        Assert.False((await authorization.AuthorizeAsync(
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], AccountSessionDefaults.Scheme)),
            bare)).Succeeded);
    }

    [Fact]
    public void CurrentUserAccessorRefusesWithoutAnAccountsPolicyOrSession()
    {
        using var factory = CreateFactory(open: false);
        using var scope = factory.Services.CreateScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUserAccessor>();

        accessor.HttpContext = null;
        Assert.Throws<InvalidOperationException>(currentUser.GetRequired);

        var noEndpoint = new DefaultHttpContext();
        accessor.HttpContext = noEndpoint;
        Assert.Contains("Accounts policy", Assert.Throws<InvalidOperationException>(currentUser.GetRequired).Message, StringComparison.Ordinal);

        var emptyMetadata = new DefaultHttpContext();
        emptyMetadata.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "empty"));
        accessor.HttpContext = emptyMetadata;
        Assert.Contains("Accounts policy", Assert.Throws<InvalidOperationException>(currentUser.GetRequired).Message, StringComparison.Ordinal);

        var bareAuthorize = new DefaultHttpContext();
        bareAuthorize.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AuthorizeAttribute()), "bare"));
        accessor.HttpContext = bareAuthorize;
        Assert.Contains("Accounts policy", Assert.Throws<InvalidOperationException>(currentUser.GetRequired).Message, StringComparison.Ordinal);

        var withoutPolicy = new DefaultHttpContext();
        withoutPolicy.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AllowAnonymousAttribute()), "anonymous"));
        accessor.HttpContext = withoutPolicy;
        var refusal = Assert.Throws<InvalidOperationException>(currentUser.GetRequired);
        Assert.Contains("Accounts policy", refusal.Message, StringComparison.Ordinal);

        var otherPolicy = new DefaultHttpContext();
        otherPolicy.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AuthorizeAttribute("SomethingElse")), "other"));
        accessor.HttpContext = otherPolicy;
        Assert.Throws<InvalidOperationException>(currentUser.GetRequired);

        // The policy is declared but no session resolved a persisted user.
        var noSession = new DefaultHttpContext();
        noSession.SetEndpoint(new Endpoint(
            null,
            new EndpointMetadataCollection(new AuthorizeAttribute(AccountsPolicies.AuthenticatedUser)),
            "policy"));
        accessor.HttpContext = noSession;
        refusal = Assert.Throws<InvalidOperationException>(currentUser.GetRequired);
        Assert.Contains("persisted user", refusal.Message, StringComparison.Ordinal);
        accessor.HttpContext = null;
    }

    [Theory]
    [InlineData("http://evil.example" + SessionPath)]
    [InlineData("http://evil.example/dev/mailbox")]
    [InlineData("http://evil.example" + CatalogPath)]
    [InlineData("http://localhost.evil.example" + SessionPath)]
    [InlineData("http://127.0.0.2" + SessionPath)]
    public async Task ForeignHostIsRefusedBeforeAnyEndpoint(string url)
    {
        using var factory = CreateFactory(open: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(url), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("http://localhost" + SessionPath)]
    [InlineData("http://localhost:4100" + SessionPath)]
    [InlineData("http://127.0.0.1:4100" + SessionPath)]
    [InlineData("http://LOCALHOST/dev/mailbox")]
    public async Task LoopbackHostsAreAccepted(string url)
    {
        using var factory = CreateFactory(open: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(url), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task IssuerHostIsAcceptedBesideTheLoopbackHosts()
    {
        using var factory = CreateFactory(
            open: true,
            settings: new Dictionary<string, string?> { ["Identity:Issuer"] = "https://grimoire.example.test" });
        using var client = factory.CreateClient();

        using var issuer = await client.GetAsync(new Uri("http://grimoire.example.test" + SessionPath), TestContext.Current.CancellationToken);
        using var foreign = await client.GetAsync(new Uri("http://other.example.test" + SessionPath), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, issuer.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
    }

    [Theory]
    [InlineData("GET", SessionPath)]
    [InlineData("GET", AntiforgeryPath)]
    [InlineData("DELETE", SessionPath)]
    [InlineData("POST", AccessPath)]
    [InlineData("POST", ConsumePath)]
    [InlineData("GET", CatalogPath)]
    public async Task ClosedGateAnswersIdentityUnavailable(string method, string path)
    {
        using var factory = CreateFactory(open: false);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("Cookie", $"{AccountTestHosts.SessionCookie}=forged-session-value");
        if (method == "POST")
        {
            request.Content = new StringContent("{\"email\":\"a@example.test\"}", Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TargetIdentityGate.IdentityUnavailableType, problem.RootElement.GetProperty("type").GetString());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Null(response.Headers.Location);
    }

    /// <summary>
    /// Slice 2 review obligation: with the gate closed, an authorization-driven
    /// authenticate, challenge, or forbid never reaches the Accounts handler beyond a
    /// no-result answer. The control run with the gate open proves the probe reaches it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ClosedGateKeepsAuthorizationDrivenCallsAwayFromTheSessionHandler(bool open)
    {
        var counter = new SessionHandlerCounter();
        using var factory = CreateFactory(open, configureServices: services =>
        {
            services.AddSingleton(counter);
            services.PostConfigure<AuthenticationOptions>(static options =>
                options.SchemeMap[AccountSessionDefaults.Scheme].HandlerType = typeof(CountingSessionHandler));
            services.AddSingleton<IStartupFilter, AuthenticationProbeStartupFilter>();
        });
        using var client = factory.CreateClient();
        var cancellationToken = TestContext.Current.CancellationToken;

        // The authorization middleware's own calls, through the AuthenticatedUser policy.
        using (var request = new HttpRequestMessage(HttpMethod.Get, CatalogPath))
        {
            request.Headers.Add("Cookie", $"{AccountTestHosts.SessionCookie}=forged-session-value");
            using var catalog = await client.SendAsync(request, cancellationToken);
            Assert.Equal(open ? HttpStatusCode.Unauthorized : HttpStatusCode.ServiceUnavailable, catalog.StatusCode);
        }

        foreach (var operation in new[] { "authenticate", "challenge", "forbid" })
        {
            using var probe = await client.GetAsync($"/__test/auth/{operation}", cancellationToken);
            if (open)
            {
                continue;
            }

            if (operation == "authenticate")
            {
                Assert.Equal("none", await probe.Content.ReadAsStringAsync(cancellationToken));
            }
            else
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, probe.StatusCode);
                using var problem = await ReadProblemAsync(probe);
                Assert.Equal(TargetIdentityGate.IdentityUnavailableType, problem.RootElement.GetProperty("type").GetString());
            }
        }

        if (open)
        {
            Assert.True(counter.Authenticate > 0);
            Assert.True(counter.Challenge > 0);
            Assert.True(counter.Forbid > 0);
        }
        else
        {
            Assert.Equal(0, counter.Authenticate);
            Assert.Equal(0, counter.Challenge);
            Assert.Equal(0, counter.Forbid);
        }
    }

    /// <summary>
    /// Defense in depth beside the path policy scheme: even a call that names the session
    /// scheme directly, as the <c>AuthenticatedUser</c> policy does, cannot let a valid
    /// cookie authenticate <c>/api/v1</c>, the protocol paths, or anything outside
    /// <c>/app-api/**</c>.
    /// </summary>
    [Theory]
    [InlineData("/app-api/__probe", "success")]
    [InlineData("/APP-API/__probe", "success")]
    [InlineData("/api/v1/__probe", "none")]
    [InlineData("/openid/__probe", "none")]
    [InlineData("/oauth/__probe", "none")]
    [InlineData("/dev/__probe", "none")]
    [InlineData("/app-apix/__probe", "none")]
    [InlineData("/__probe", "none")]
    public async Task SessionCookieAuthenticatesOnlyUnderAppApiEvenWhenTheSchemeIsNamed(string path, string expected)
    {
        var cookie = string.Empty;
        using var factory = CreateFactory(open: false, configureServices: services =>
        {
            cookie = AccountTestHosts.AddSignedInTestSession(
                services,
                new InMemoryBrowserSessionStore(),
                Guid.Parse("70000000-0000-0000-0000-000000000007"),
                "probe@example.test");
            services.AddSingleton<IStartupFilter, NamedSchemeProbeStartupFilter>();
        });
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Cookie", $"{AccountTestHosts.SessionCookie}={cookie}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AnonymousSessionStatusCarriesOnlyAuthenticatedAdministratorAndProviders()
    {
        using var factory = CreateFactory(open: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(SessionPath, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"authenticated":false,"isAdministrator":false,"providers":[]}""", body);
        AssertAccountResponseHeaders(response);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        using var document = JsonDocument.Parse(body);
        TargetOpenApiDocument.AssertConformsToResponse(SessionPath, 200, "application/json", document.RootElement);
    }

    [Fact]
    public async Task SignedInSessionStatusCarriesTheUserEmailAndRecencyExpiry()
    {
        var store = new InMemoryBrowserSessionStore();
        var userId = Guid.NewGuid();
        var holder = new SessionCookieHolder();
        using var factory = CreateFactory(open: false, configureServices: services =>
        {
            holder.Value = AccountTestHosts.AddSignedInTestSession(services, store, userId, "status@example.test");
        });
        using var client = factory.CreateRawClient();
        var browser = new AccountBrowser(client);
        browser.Cookies[AccountTestHosts.SessionCookie] = holder.Value!;

        using var request = new HttpRequestMessage(HttpMethod.Get, SessionPath);
        using var response = await browser.SendAsync(request, TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var root = body.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertAccountResponseHeaders(response);
        Assert.True(root.GetProperty("authenticated").GetBoolean());
        Assert.Equal(userId, root.GetProperty("userId").GetGuid());
        Assert.Equal("status@example.test", root.GetProperty("email").GetString());
        var expiry = root.GetProperty("recentAuthenticationExpiresAt").GetDateTimeOffset();
        Assert.InRange(expiry - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));
        Assert.Equal(0, root.GetProperty("providers").GetArrayLength());
        TargetOpenApiDocument.AssertConformsToResponse(SessionPath, 200, "application/json", root);
    }

    [Fact]
    public async Task AntiforgeryTokenEndpointIssuesAStrictHttpOnlyCookie()
    {
        using var factory = CreateFactory(open: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(AntiforgeryPath, TestContext.Current.CancellationToken);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertAccountResponseHeaders(response);
        Assert.False(string.IsNullOrEmpty(body.RootElement.GetProperty("token").GetString()));
        Assert.Equal("X-XSRF-TOKEN", body.RootElement.GetProperty("headerName").GetString());
        Assert.Equal("__RequestVerificationToken", body.RootElement.GetProperty("formFieldName").GetString());
        var cookie = SetCookies.Find(response, AccountTestHosts.AntiforgeryCookie);
        Assert.NotNull(cookie);
        Assert.True(cookie.HttpOnly);
        Assert.Equal(Microsoft.Net.Http.Headers.SameSiteMode.Strict, cookie.SameSite);
        Assert.Equal("/", cookie.Path.ToString());
        Assert.Null(cookie.Expires);
        Assert.False(response.Headers.Contains("X-Frame-Options"));
        TargetOpenApiDocument.AssertConformsToResponse(AntiforgeryPath, 200, "application/json", body.RootElement);
    }

    /// <summary>
    /// Antiforgery runs before any body is read or any database work: a missing or wrong
    /// token, or a token bound to anonymous presented by a signed-in browser, is the
    /// <c>antiforgery</c> problem.
    /// </summary>
    [Theory]
    [InlineData("missing", "POST", AccessPath)]
    [InlineData("wrong", "POST", AccessPath)]
    [InlineData("missing", "POST", ConsumePath)]
    [InlineData("missing", "DELETE", SessionPath)]
    [InlineData("wrong", "DELETE", SessionPath)]
    [InlineData("anonymous-token-after-sign-in", "DELETE", SessionPath)]
    [InlineData("anonymous-token-after-sign-in", "POST", AccessPath)]
    public async Task UnsafeAccountRequestWithoutAValidTokenIsRefused(string variant, string method, string path)
    {
        var store = new InMemoryBrowserSessionStore();
        var userId = Guid.NewGuid();
        var holder = new SessionCookieHolder();
        using var factory = CreateFactory(open: false, configureServices: services =>
        {
            holder.Value = AccountTestHosts.AddSignedInTestSession(services, store, userId, "csrf@example.test");
        });
        using var client = factory.CreateRawClient();
        var browser = new AccountBrowser(client);
        var cancellationToken = TestContext.Current.CancellationToken;
        if (variant != "missing")
        {
            await browser.FetchAntiforgeryAsync(cancellationToken);
        }

        if (variant == "wrong")
        {
            browser.AntiforgeryToken = "CfDJ8-not-a-real-token";
        }

        if (variant == "anonymous-token-after-sign-in")
        {
            browser.Cookies[AccountTestHosts.SessionCookie] = holder.Value!;
            browser.ExpectedUser = userId;
        }

        var readsBefore = store.Reads;
        using var response = method == "DELETE"
            ? await browser.DeleteSessionAsync(cancellationToken)
            : await browser.PostJsonAsync(
                path,
                new Dictionary<string, object?> { ["email"] = "csrf@example.test", ["token"] = "x" },
                cancellationToken);
        using var problem = await ReadProblemAsync(response);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(400, problem.RootElement.GetProperty("status").GetInt32());
        AssertAccountResponseHeaders(response);
        Assert.Null(SetCookies.Find(response, AccountTestHosts.SessionCookie));
        Assert.True(store.Reads - readsBefore <= 1, "Only authentication may read the session store.");
        TargetOpenApiDocument.AssertConformsToResponse(path, 400, ProblemJson, problem.RootElement, method == "DELETE" ? "delete" : "post");
    }

    [Fact]
    public async Task AnonymousLogoutWithAnAnonymousTokenClearsTheCookie()
    {
        using var factory = CreateFactory(open: true);
        using var client = factory.CreateRawClient();
        var browser = new AccountBrowser(client);
        await browser.FetchAntiforgeryAsync(TestContext.Current.CancellationToken);

        using var response = await browser.DeleteSessionAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        AssertAccountResponseHeaders(response);
        var cleared = SetCookies.Find(response, AccountTestHosts.SessionCookie);
        Assert.NotNull(cleared);
        Assert.Equal(string.Empty, cleared.Value.ToString());
        Assert.True(cleared.Expires < DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// Program reports a startup failure as the redacted process event and exits, so the
    /// test host only sees that it never started; the validator itself names the rule.
    /// <see cref="Diagnostics.TargetProcessFailureBoundaryTests"/> checks the real process.
    /// </summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void MailPreviewOutsideDevelopmentFailsStartup(string environment)
    {
        using var factory = CreateFactory(
            open: false,
            environment: environment,
            settings: new Dictionary<string, string?> { ["Identity:MailPreview:Enabled"] = "true" });

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var result = Validate(environment, new AccountsOptions
        {
            Issuer = "http://localhost:4100",
            MailPreview = { Enabled = true }
        });
        Assert.True(result.Failed);
        Assert.Contains("Identity:MailPreview:Enabled", result.FailureMessage, StringComparison.Ordinal);
        Assert.True(Validate(Environments.Development, new AccountsOptions
        {
            Issuer = "http://localhost:4100",
            MailPreview = { Enabled = true }
        }).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a url")]
    [InlineData("http://grimoire.example.test")]
    [InlineData("https://grimoire.example.test/path")]
    [InlineData("https://grimoire.example.test/?x=1")]
    [InlineData("https://grimoire.example.test/#x")]
    [InlineData("https://user:secret@grimoire.example.test")]
    [InlineData("ftp://localhost")]
    public void UnusableIssuerFailsStartup(string issuer)
    {
        using var factory = CreateFactory(
            open: false,
            settings: new Dictionary<string, string?> { ["Identity:Issuer"] = issuer });

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var result = Validate(Environments.Development, new AccountsOptions { Issuer = issuer });
        Assert.True(result.Failed);
        Assert.Contains("Identity:Issuer", result.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(" http://localhost:4100")]
    [InlineData("http://localhost:4100 ")]
    [InlineData("http://localhost:4100\n")]
    [InlineData("\thttps://grimoire.example.test")]
    public void IssuerWithSurroundingWhitespaceIsUnusable(string issuer)
    {
        Assert.True(Validate(Environments.Development, new AccountsOptions { Issuer = issuer }).Failed);
    }

    [Theory]
    [InlineData("http://localhost:4100", "http://localhost:4100")]
    [InlineData("http://127.0.0.1:4100/", "http://127.0.0.1:4100")]
    [InlineData("http://[::1]:4100", "http://[::1]:4100")]
    [InlineData("https://grimoire.example.test", "https://grimoire.example.test")]
    [InlineData("HTTPS://Grimoire.Example.TEST:443/", "https://grimoire.example.test")]
    [InlineData("http://LOCALHOST:80", "http://localhost")]
    public void UsableIssuerPassesValidationAndYieldsItsParsedOrigin(string issuer, string origin)
    {
        var options = new AccountsOptions { Issuer = issuer };

        Assert.True(Validate(Environments.Production, options).Succeeded);
        Assert.Equal(origin, options.IssuerOrigin);
    }

    [Theory]
    [InlineData("Development", "Target:BootstrapPrincipal:Enabled", "false")]
    [InlineData("Development", "Target:BootstrapPrincipal:Enabled", "true")]
    [InlineData("Production", "Target:BootstrapPrincipal:Subject", "local-development")]
    [InlineData("Production", "Target:BootstrapPrincipal", "")]
    public void AnyBootstrapPrincipalSettingFailsStartup(string environment, string key, string value)
    {
        using var factory = CreateFactory(
            open: false,
            environment: environment,
            settings: new Dictionary<string, string?> { [key] = value });

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();
        var refusal = Assert.Throws<TargetUsageException>(() => RetiredTargetConfiguration.ThrowIfPresent(configuration));
        Assert.Equal(RetiredTargetConfiguration.BootstrapPrincipalRemoved, refusal.Message);
    }

    [Fact]
    public void OtherTargetSettingsAreNotRetired()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Target:Platform:WebRole"] = "grimoire_web",
                ["Target:BootstrapPrincipalX"] = "unrelated"
            })
            .Build();

        RetiredTargetConfiguration.ThrowIfPresent(configuration);
    }

    private static ValidateOptionsResult Validate(string environment, AccountsOptions options)
    {
        var host = new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment };
        return new AccountsOptionsValidator(host).Validate(Options.DefaultName, options);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task StartupNeedsNoTargetSection(string environment)
    {
        using var factory = CreateFactory(open: false, environment: environment);
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        Assert.False(configuration.GetSection("Target:BootstrapPrincipal").Exists());
        Assert.Null(Type.GetType("Grimoire.Server.Configuration.TargetOptions, Grimoire.Server"));
    }

    [Fact]
    public async Task NoBootstrapPrincipalTypeOrSchemeRemains()
    {
        var types = typeof(Program).Assembly.GetTypes();

        Assert.DoesNotContain(types, static type =>
            type.Name.Contains("BootstrapPrincipal", StringComparison.Ordinal) ||
            type.Name is "TargetOptions" or "TargetOptionsValidator");

        using var factory = CreateFactory(open: false);
        var schemes = (await factory.Services
            .GetRequiredService<IAuthenticationSchemeProvider>()
            .GetAllSchemesAsync())
            .Select(static scheme => scheme.Name)
            .Order(StringComparer.Ordinal);

        // With no upstream provider configured, the only schemes beside the session
        // schemes are the external sign-in scheme, which never authenticates a request,
        // and the two OpenIddict schemes: the provider's own server scheme and the bearer
        // validation scheme, which the path policy scheme selects only for /api/v1.
        string[] expected =
        [
            AccountSessionDefaults.NoResultScheme,
            AccountSessionDefaults.PathPolicyScheme,
            AccountSessionDefaults.Scheme,
            Grimoire.Server.Features.Accounts.Internal.External.ExternalTicketHandler.SchemeName,
            "OpenIddict.Server.AspNetCore",
            "OpenIddict.Validation.AspNetCore"
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), schemes);
    }

    /// <summary>
    /// Identity libraries log protocol material at Debug and Information, so their
    /// categories are pinned to Warning, and Microsoft.IdentityModel shows no PII.
    /// </summary>
    [Fact]
    public void IdentityLibraryLogCategoriesArePinnedWithPiiOff()
    {
        using var factory = CreateFactory(open: false);
        var filters = factory.Services.GetRequiredService<IOptions<LoggerFilterOptions>>().Value;

        foreach (var category in new[] { "OpenIddict", "Microsoft.IdentityModel" })
        {
            Assert.Contains(filters.Rules, rule =>
                rule.CategoryName == category &&
                rule.ProviderName is null &&
                rule.LogLevel == LogLevel.Warning);
        }

        Assert.False(IdentityModelEventSource.ShowPII);
        Assert.False(IdentityModelEventSource.LogCompleteSecurityArtifact);
    }

    private static void AssertAccountResponseHeaders(HttpResponseMessage response)
    {
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    private static List<(string Name, Endpoint Endpoint)> AppApiEndpoints(TargetWebApplicationFactory factory)
    {
        return AllEndpoints(factory)
            .Where(static endpoint =>
                ((RouteEndpoint)endpoint.Endpoint).RoutePattern.RawText is { } raw &&
                (raw.StartsWith("/app-api", StringComparison.OrdinalIgnoreCase) || IsApiPattern(raw)))
            .ToList();
    }

    private static List<(string Name, Endpoint Endpoint)> AllEndpoints(TargetWebApplicationFactory factory)
    {
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints;

        // Every endpoint is a route endpoint, so none escapes the route-table checks.
        Assert.All(endpoints, static endpoint => Assert.IsAssignableFrom<RouteEndpoint>(endpoint));
        return endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(static endpoint =>
            {
                var methods = Methods(endpoint);
                return (methods.Count == 0 ? ["*"] : methods)
                    .Select(method => ($"{method} {endpoint.RoutePattern.RawText}", (Endpoint)endpoint));
            })
            .ToList();
    }

    private static IReadOnlyList<string> Methods(Endpoint endpoint)
    {
        return endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
    }

    private static async Task<JsonDocument> ReadProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(ProblemJson, response.Content.Headers.ContentType?.MediaType);
        var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
        return document;
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        var pending = new Stack<Exception>([exception]);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions)
                {
                    pending.Push(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                pending.Push(current.InnerException);
            }
        }
    }

    /// <summary>
    /// A host with no platform database. <paramref name="open"/> holds the readiness gate
    /// open with an in-memory session store and an ephemeral key ring; otherwise the gate
    /// stays closed, as it does against an unreachable database.
    /// </summary>
    private static TargetWebApplicationFactory CreateFactory(
        bool open,
        string environment = "Development",
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? configureServices = null)
    {
        return TargetWebApplicationFactory.Unreachable(settings, builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureTestServices(services =>
            {
                if (open)
                {
                    AccountTestHosts.AddInMemorySessions(services, new InMemoryBrowserSessionStore());
                }

                configureServices?.Invoke(services);
            });
        });
    }

    internal sealed class SessionHandlerCounter
    {
        public int Authenticate;
        public int Challenge;
        public int Forbid;
    }

    /// <summary>Stands in for the Accounts session handler and counts every call that reaches it.</summary>
    internal sealed class CountingSessionHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder,
        SessionHandlerCounter counter) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            Interlocked.Increment(ref counter.Authenticate);
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        protected override Task HandleChallengeAsync(AuthenticationProperties properties)
        {
            Interlocked.Increment(ref counter.Challenge);
            Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
        {
            Interlocked.Increment(ref counter.Forbid);
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
    }

    /// <summary>Authenticates any path ending in <c>/__probe</c> with the session scheme named directly.</summary>
    private sealed class NamedSchemeProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(static async (context, nextMiddleware) =>
                {
                    if (context.Request.Path.Value?.EndsWith("/__probe", StringComparison.Ordinal) is true)
                    {
                        var result = await context.AuthenticateAsync(AccountSessionDefaults.Scheme);
                        await context.Response.WriteAsync(result.None ? "none" : result.Succeeded ? "success" : "failure");
                        return;
                    }

                    await nextMiddleware(context);
                });
                next(app);
            };
        }
    }

    /// <summary>
    /// Calls authenticate, challenge, and forbid on the session scheme through
    /// <see cref="IAuthenticationService"/>, the way authorization does.
    /// </summary>
    private sealed class AuthenticationProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(static async (context, nextMiddleware) =>
                {
                    switch (context.Request.Path.Value)
                    {
                        case "/__test/auth/authenticate":
                            var result = await context.AuthenticateAsync(AccountSessionDefaults.Scheme);
                            await context.Response.WriteAsync(result.None ? "none" : result.Succeeded ? "success" : "failure");
                            return;
                        case "/__test/auth/challenge":
                            await context.ChallengeAsync(AccountSessionDefaults.Scheme);
                            return;
                        case "/__test/auth/forbid":
                            await context.ForbidAsync(AccountSessionDefaults.Scheme);
                            return;
                        default:
                            await nextMiddleware(context);
                            return;
                    }
                });
                next(app);
            };
        }
    }
}
