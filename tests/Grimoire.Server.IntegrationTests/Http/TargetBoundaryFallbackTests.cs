using System.Net;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Http;

/// <summary>
/// The <c>/app-api</c> and <c>/health</c> boundary fallbacks: an unknown path is a
/// redacted <c>404</c> for every method, never a <c>401</c>, an antiforgery <c>400</c>,
/// or the SPA shell.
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
