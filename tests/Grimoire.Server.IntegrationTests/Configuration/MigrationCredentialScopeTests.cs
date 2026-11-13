using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Grimoire.Server.IntegrationTests.Configuration;

/// <summary>
/// The DDL-owning migrator credential belongs to migration mode only: neither the
/// shipped web configuration nor the web launch profile carries it.
/// </summary>
public sealed class MigrationCredentialScopeTests
{
    private const string MigrationsVariable = "ConnectionStrings__PlatformMigrations";

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task WebModeStartsWithoutTheMigrationCredential(string environment)
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment(environment));
        using var client = factory.CreateClient();

        var configuration = factory.Services.GetRequiredService<IConfiguration>();
        using var response = await client.GetAsync(
            "/health/live",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(configuration.GetConnectionString("PlatformMigrations"));
        Assert.False(string.IsNullOrWhiteSpace(configuration.GetConnectionString("Platform")));
    }

    [Fact]
    public void ShippedAppSettingsDoNotCarryTheMigrationCredential()
    {
        foreach (var file in new[] { "appsettings.json", "appsettings.Development.json" })
        {
            using var document = JsonDocument.Parse(File.ReadAllText(ServerFile(file)));
            var hasMigrations = document.RootElement.TryGetProperty(
                    "ConnectionStrings",
                    out var connectionStrings) &&
                connectionStrings.TryGetProperty("PlatformMigrations", out _);

            Assert.False(hasMigrations, $"{file} carries ConnectionStrings:PlatformMigrations.");
        }
    }

    [Fact]
    public void OnlyTheMigrateLaunchProfileCarriesTheMigrationCredential()
    {
        using var document = JsonDocument.Parse(
            File.ReadAllText(ServerFile(Path.Combine("Properties", "launchSettings.json"))));
        var profiles = document.RootElement.GetProperty("profiles");

        foreach (var profile in profiles.EnumerateObject())
        {
            var hasMigrations = profile.Value.TryGetProperty("environmentVariables", out var variables) &&
                variables.TryGetProperty(MigrationsVariable, out _);
            var isMigrate = profile.Value.TryGetProperty("commandLineArgs", out var arguments) &&
                arguments.GetString() == "migrate";

            Assert.True(
                hasMigrations == isMigrate,
                $"Launch profile {profile.Name} {(hasMigrations ? "carries" : "lacks")} {MigrationsVariable}.");
        }

        var migrate = profiles
            .GetProperty("migrate")
            .GetProperty("environmentVariables")
            .GetProperty(MigrationsVariable)
            .GetString();
        Assert.Contains("Username=grimoire_migrator", migrate, StringComparison.Ordinal);
    }

    private static string ServerFile(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "src", "backend", "Grimoire.Server", relativePath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"Could not locate the server's {relativePath}.");
    }
}
