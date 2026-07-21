using System.Net;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests;

public sealed class BootstrapPrincipalGuardTests
{
    private const string RawPathSecret = "raw-path-secret-4f98a1";
    private const string RawQuerySecret = "raw-query-secret-6d10c3";

    [Fact]
    public void EnabledBootstrapPrincipalIsRejectedOutsideDevelopment()
    {
        using var factory = CreateFactory(Environments.Production, bootstrapPrincipalEnabled: true);

        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
    }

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
        using var factory = CreateFactory(
            Environments.Development,
            bootstrapPrincipalEnabled: true,
            logs);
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
            static entry => entry.EventId.Id == 1000);
        Assert.Equal(expectedRouteTemplate, completion.Properties["route"]);

        var emitted = string.Join('\n', logs.Entries.Select(static entry => entry.SearchableText));
        Assert.DoesNotContain(RawPathSecret, emitted, StringComparison.Ordinal);
        Assert.DoesNotContain(RawQuerySecret, emitted, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environment,
        bool bootstrapPrincipalEnabled,
        ILoggerProvider? logs = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(logs));
            }

            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Target:BootstrapPrincipal:Enabled"] = bootstrapPrincipalEnabled.ToString()
                });
            });
        });
    }
}
