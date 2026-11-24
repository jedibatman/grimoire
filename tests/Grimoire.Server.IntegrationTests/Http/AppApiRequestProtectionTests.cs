using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Http;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The <c>/app-api</c> request-protection filters on a minimal host with a probe write
/// endpoint, so the filters are tested on their own. The expected-user filter runs before
/// antiforgery and before the handler reads anything; a principal switch gets the
/// <c>409</c> with no user ID, never an antiforgery rejection.
/// </summary>
public sealed class AppApiRequestProtectionTests : IAsyncDisposable
{
    private const string UserHeader = "X-Test-User";
    private static readonly Guid UserA = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
    private static readonly Guid UserB = Guid.Parse("b0000000-0000-0000-0000-00000000000b");

    private readonly ProbeHost _host = new();

    [Fact]
    public async Task MissingExpectedUserIsPrincipalChangedBeforeAntiforgery()
    {
        using var response = await _host.PostAsync("/app-api/probe/write", user: UserA, expected: null, token: null);

        await AssertPrincipalChangedAsync(response);
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Theory]
    [InlineData("other-user")]
    [InlineData("not-a-guid")]
    [InlineData("duplicate")]
    [InlineData("anonymous")]
    public async Task WrongExpectedUserIsPrincipalChangedEvenWithAValidToken(string variant)
    {
        var token = await _host.FetchTokenAsync(variant == "anonymous" ? null : UserA);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/app-api/probe/write")
        {
            Content = new StringContent("{\"value\":1}", Encoding.UTF8, "application/json")
        };
        if (variant != "anonymous")
        {
            request.Headers.Add(UserHeader, UserA.ToString());
        }

        switch (variant)
        {
            case "other-user":
                request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, UserB.ToString());
                break;
            case "not-a-guid":
                request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, "user-a");
                break;
            case "duplicate":
                request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, [UserA.ToString(), UserA.ToString()]);
                break;
            default:
                request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, UserA.ToString());
                break;
        }

        request.Headers.Add(AppApiRequestProtection.AntiforgeryHeader, token);
        using var response = await _host.SendAsync(request);

        await AssertPrincipalChangedAsync(response);
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Fact]
    public async Task MatchingExpectedUserWithoutATokenIsTheAntiforgeryProblem()
    {
        using var response = await _host.PostAsync("/app-api/probe/write", user: UserA, expected: UserA, token: null);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Fact]
    public async Task TokenFetchedForAnotherUserIsTheAntiforgeryProblem()
    {
        var tokenForB = await _host.FetchTokenAsync(UserB);

        using var response = await _host.PostAsync("/app-api/probe/write", user: UserA, expected: UserA, token: tokenForB);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("urn:grimoire:problem:antiforgery", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(0, _host.HandlerCalls);
    }

    [Fact]
    public async Task MatchingExpectedUserAndTokenReachTheHandler()
    {
        var token = await _host.FetchTokenAsync(UserA);

        using var response = await _host.PostAsync("/app-api/probe/write", user: UserA, expected: UserA, token: token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _host.HandlerCalls);
    }

    [Fact]
    public async Task ExemptEndpointNeedsNoExpectedUserButStillNeedsAToken()
    {
        var token = await _host.FetchTokenAsync(null);

        using (var withToken = await _host.PostAsync("/app-api/probe/exempt", user: null, expected: null, token: token))
        {
            Assert.Equal(HttpStatusCode.OK, withToken.StatusCode);
        }

        using (var withoutToken = await _host.PostAsync("/app-api/probe/exempt", user: null, expected: null, token: null))
        {
            Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        }

        Assert.Equal(1, _host.HandlerCalls);
    }

    [Fact]
    public async Task SafeMethodsRunNeitherFilter()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/app-api/probe/read");
        request.Headers.Add(UserHeader, UserA.ToString());

        using var response = await _host.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, _host.HandlerCalls);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
    }

    private static async Task AssertPrincipalChangedAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("urn:grimoire:problem:principal-changed", problem.RootElement.GetProperty("type").GetString());
        Assert.Equal(409, problem.RootElement.GetProperty("status").GetInt32());
        Assert.DoesNotContain(UserA.ToString(), body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(UserB.ToString(), body, StringComparison.OrdinalIgnoreCase);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// A minimal host with the real filters and antiforgery options. Its test scheme
    /// signs a request in as the GUID in <c>X-Test-User</c> with the same <c>sub</c>
    /// claim the session handler issues.
    /// </summary>
    private sealed class ProbeHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;
        private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);
        private int _handlerCalls;

        public ProbeHost()
        {
            var builder = WebApplication.CreateBuilder();
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Services.AddGrimoireProblemDetails();
            builder.Services.AddAppApiAntiforgery();
            builder.Services
                .AddAuthentication(TestUserHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestUserHandler>(TestUserHandler.SchemeName, null);
            builder.Services.AddAuthorization();
            _app = builder.Build();
            _app.UseAuthentication();
            _app.MapGet("/app-api/probe/token", static (HttpContext context, IAntiforgery antiforgery) =>
                antiforgery.GetAndStoreTokens(context).RequestToken!);

            var group = _app.MapGroup("/app-api/probe").RequireAppApiRequestProtection();
            group.MapPost("/write", async (HttpContext context) =>
            {
                Interlocked.Increment(ref _handlerCalls);
                using var reader = new StreamReader(context.Request.Body);
                await reader.ReadToEndAsync(context.RequestAborted);
                return Results.Ok();
            });
            group.MapPost("/exempt", () =>
            {
                Interlocked.Increment(ref _handlerCalls);
                return Results.Ok();
            }).AllowWithoutExpectedUser();
            group.MapGet("/read", () =>
            {
                Interlocked.Increment(ref _handlerCalls);
                return Results.Ok();
            });
            _app.StartAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
            _client = _app.GetTestClient();
        }

        public int HandlerCalls => Volatile.Read(ref _handlerCalls);

        public async Task<string> FetchTokenAsync(Guid? user)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/app-api/probe/token");
            if (user is { } id)
            {
                request.Headers.Add(UserHeader, id.ToString());
            }

            using var response = await SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        }

        public async Task<HttpResponseMessage> PostAsync(string path, Guid? user, Guid? expected, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new StringContent("{\"value\":1}", Encoding.UTF8, "application/json")
            };
            if (user is { } id)
            {
                request.Headers.Add(UserHeader, id.ToString());
            }

            if (expected is { } expectedUser)
            {
                request.Headers.Add(AppApiRequestProtection.ExpectedUserHeader, expectedUser.ToString());
            }

            if (token is not null)
            {
                request.Headers.Add(AppApiRequestProtection.AntiforgeryHeader, token);
            }

            return await SendAsync(request);
        }

        public async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            if (_cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(static cookie => $"{cookie.Key}={cookie.Value}")));
            }

            var response = await _client.SendAsync(request, TestContext.Current.CancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                foreach (var value in values)
                {
                    if (SetCookieHeaderValue.TryParse(value, out var cookie))
                    {
                        _cookies[cookie.Name.ToString()] = cookie.Value.ToString();
                    }
                }
            }

            return response;
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.DisposeAsync();
        }
    }

    private sealed class TestUserHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "TestUser";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(UserHeader, out var value))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new Claim(GrimoireClaimTypes.Subject, value.ToString())],
                SchemeName,
                GrimoireClaimTypes.Subject,
                roleType: null);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
