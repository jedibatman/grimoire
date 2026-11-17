using System.Net;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The <c>/app-api</c>, <c>/health</c>, protocol, <c>/api/v1</c>, and <c>/api</c> boundary fallbacks:
/// an unknown path is a redacted <c>404</c> for every method, never a <c>401</c>, an
/// antiforgery <c>400</c>, or the SPA shell.
/// </summary>
public sealed class TargetBoundaryFallbackTests
{
    private const string RawPathSecret = "raw-path-secret-4f98a1";
    private const string RawQuerySecret = "raw-query-secret-6d10c3";

    [Theory]
    [InlineData(
        "/app-api",
        "/app-api/{**path}",
        "urn:grimoire:problem:target-api")]
    [InlineData(
        "/health",
        "/health/{**path}",
        "urn:grimoire:problem:health")]
    [InlineData(
        "/api",
        "/api/{**path}",
        "urn:grimoire:problem:target-api")]
    [InlineData(
        "/api/v2",
        "/api/{**path}",
        "urn:grimoire:problem:target-api")]
    public async Task UnknownBoundaryRouteRedactsRawPathAndQuery(
        string routePrefix,
        string expectedRouteTemplate,
        string expectedInstance)
    {
        using var logs = new TestLogCollectorProvider();
        using var factory = CreateFactory(logs);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(
            $"{routePrefix}/{RawPathSecret}?secret={RawQuerySecret}",
            TestContext.Current.CancellationToken);
        var responseBody = await response.Content.ReadAsStringAsync(
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(RawPathSecret, responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, responseBody, StringComparison.Ordinal);

        using var problem = JsonDocument.Parse(responseBody);
        var root = problem.RootElement;
        var extensionNames = root
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToArray();

        Assert.Equal(404, root.GetProperty("status").GetInt32());
        Assert.Equal(expectedInstance, root.GetProperty("instance").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.DoesNotContain("stackTrace", extensionNames, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", extensionNames, StringComparer.OrdinalIgnoreCase);

        var completion = Assert.Single(
            logs.Entries,
            TargetLogEvents.IsRequestCompleted);
        Assert.Equal(expectedRouteTemplate, completion.Properties["route"]);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(RawPathSecret, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, emitted, StringComparison.Ordinal);
    }

    /// <summary>
    /// The antiforgery and expected-user filters attach to the feature route groups, not
    /// to the boundary fallback, so an unsafe method on an unknown path is still the
    /// redacted <c>404</c>.
    /// </summary>
    [Theory]
    [InlineData("POST")]
    [InlineData("DELETE")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task UnsafeMethodOnUnknownAppApiPathIsTheRedacted404(string method)
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/app-api/{RawPathSecret}");
        request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(RawPathSecret, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("urn:grimoire:problem:target-api", problem.RootElement.GetProperty("instance").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>
    /// The provider's protocol roots: once the gate is open, an unknown path or method
    /// under them is the redacted <c>404</c>, never the shell.
    /// </summary>
    [Theory]
    [InlineData("GET", "/oauth")]
    [InlineData("POST", "/oauth")]
    [InlineData("GET", "/openid")]
    [InlineData("DELETE", "/openid")]
    [InlineData("GET", "/.well-known")]
    [InlineData("PUT", "/.well-known")]
    public async Task UnknownProtocolPathIsTheRedacted404(string method, string root)
    {
        using var logs = new TestLogCollectorProvider();
        await using var factory = CreateOpenGateFactory(logs);
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(new HttpMethod(method), $"{root}/{RawPathSecret}?secret={RawQuerySecret}");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(RawPathSecret, body, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, body, StringComparison.Ordinal);
        using var problem = JsonDocument.Parse(body);
        Assert.Equal("urn:grimoire:problem:target-api", problem.RootElement.GetProperty("instance").GetString());
        var completion = Assert.Single(logs.Entries, TargetLogEvents.IsRequestCompleted);
        Assert.Equal($"{root}/{{**path}}", completion.Properties["route"]);
    }

    /// <summary>
    /// An unknown public API path answers exactly as Phoenix did, for any method, with or
    /// without a bearer token.
    /// </summary>
    [Theory]
    [InlineData("GET", null)]
    [InlineData("POST", null)]
    [InlineData("DELETE", null)]
    [InlineData("GET", "not-a-token")]
    [InlineData("PATCH", "not-a-token")]
    public async Task UnknownPublicApiPathIsTheErrorsEnvelope404(string method, string? bearer)
    {
        await using var factory = CreateOpenGateFactory();
        using var client = factory.CreateClient(new() { AllowAutoRedirect = false });
        using var request = new HttpRequestMessage(new HttpMethod(method), $"/api/v1/{RawPathSecret}?secret={RawQuerySecret}");
        if (bearer is not null)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        }

        if (method != "GET" && method != "DELETE")
        {
            request.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(
            """{"errors":{"detail":"Not Found"}}""",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    /// <summary>A host whose identity gate is held open without a database.</summary>
    private static TargetWebApplicationFactory CreateOpenGateFactory(ILoggerProvider? logs = null)
    {
        return TargetWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.ConfigureTestServices(services =>
                Accounts.AccountTestHosts.AddInMemorySessions(services, new Accounts.InMemoryBrowserSessionStore()));
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }
        });
    }

    private static TargetWebApplicationFactory CreateFactory(ILoggerProvider? logs = null)
    {
        return TargetWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }
        });
    }
}
