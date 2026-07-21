using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests;

public sealed class BootstrapPrincipalGuardTests
{
    [Fact]
    public void EnabledBootstrapPrincipalIsRejectedOutsideDevelopment()
    {
        using var factory = CreateFactory(Environments.Production, bootstrapPrincipalEnabled: true);

        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(
            "may be enabled only in the Development environment",
            exception.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownApiRouteReturnsProblemDetailsInsteadOfTheSpaShell()
    {
        using var factory = CreateFactory(Environments.Development, bootstrapPrincipalEnabled: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/app-api/not-a-real-endpoint", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        await using var content = await response.Content.ReadAsStreamAsync(
            TestContext.Current.CancellationToken);
        using var problem = await JsonDocument.ParseAsync(
            content,
            cancellationToken: TestContext.Current.CancellationToken);
        var root = problem.RootElement;
        var extensionNames = root
            .EnumerateObject()
            .Select(static property => property.Name)
            .ToArray();

        Assert.Equal(404, root.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
        Assert.DoesNotContain("stackTrace", extensionNames, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("exception", extensionNames, StringComparer.OrdinalIgnoreCase);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        string environment,
        bool bootstrapPrincipalEnabled)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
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
