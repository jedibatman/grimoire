using System.Diagnostics;
using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

public sealed class TargetProcessFailureBoundaryTests
{
    private const string ConfigurationSecret = "configuration-secret-c9218f";
    private const string ConnectionSecret = "connection-secret-a19d7e";
    private const string ProcessBoundaryCategory = "Grimoire.Server.ProcessBoundary";

    [Fact]
    public async Task NonDevelopmentBootstrapRefusalIsRedacted()
    {
        var result = await RunServerAsync(
            "web",
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Production",
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                ["Target__BootstrapPrincipal__Enabled"] = "true",
                ["Target__BootstrapPrincipal__Subject"] = ConfigurationSecret
            });

        AssertFailure(
            result,
            expectedRoute: "web",
            expectedReason: "target_configuration_invalid",
            ConfigurationSecret);
    }

    [Theory]
    [InlineData("migrate", "migrate", "target_migration_failed")]
    [InlineData("inspect-legacy", "inspect_legacy", "target_inspection_failed")]
    public async Task CommandFailureIsRedacted(
        string mode,
        string expectedRoute,
        string expectedReason)
    {
        var unreachableConnection =
            $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";
        var result = await RunServerAsync(
            mode,
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["Target__BootstrapPrincipal__Enabled"] = "false",
                ["ConnectionStrings__Platform"] = unreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = unreachableConnection,
                ["ConnectionStrings__LegacyCatalog"] = unreachableConnection
            });

        AssertFailure(result, expectedRoute, expectedReason, ConnectionSecret);
    }

    [Fact]
    public async Task MigrateWithoutTheMigrationConnectionFailsWithItsOwnReason()
    {
        var unreachableConnection =
            $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";
        var result = await RunServerAsync(
            "migrate",
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["Target__BootstrapPrincipal__Enabled"] = "false",
                ["ConnectionStrings__Platform"] = unreachableConnection,
                // appsettings.json no longer carries the migrator credential; blank it in
                // case the developer's shell exports one.
                ["ConnectionStrings__PlatformMigrations"] = string.Empty
            });

        AssertFailure(result, "migrate", "target_migration_connection_missing", ConnectionSecret);
    }

    private static async Task<ProcessResult> RunServerAsync(
        string mode,
        IReadOnlyDictionary<string, string?> environment)
    {
        var serverAssembly = typeof(Program).Assembly.Location;
        var workingDirectory = Path.GetDirectoryName(serverAssembly)
            ?? throw new InvalidOperationException("Server assembly directory is unavailable.");
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(serverAssembly);
        startInfo.ArgumentList.Add(mode);

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Target process could not be started.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        return new ProcessResult(
            process.ExitCode,
            await stdoutTask,
            await stderrTask);
    }

    private static void AssertFailure(
        ProcessResult result,
        string expectedRoute,
        string expectedReason,
        string secret)
    {
        Assert.Equal(1, result.ExitCode);

        var combined = $"{result.StandardOutput}\n{result.StandardError}";
        Assert.DoesNotContain(secret, combined, StringComparison.Ordinal);
        Assert.DoesNotContain("Unhandled exception", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StackTrace", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("/Users/", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", combined, StringComparison.OrdinalIgnoreCase);

        // Every emitted line must be a structured JSON event (a raw exception or stack
        // trace would not parse), and exactly one is the process-boundary failure.
        // Other structured events, such as lifecycle logs, are tolerated.
        var lines = combined
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var events = lines.Select(ParseJsonLine).ToArray();
        using var boundaryEvent = Assert.Single(
            events,
            static parsed => parsed.RootElement.TryGetProperty("Category", out var category) &&
                category.GetString() == ProcessBoundaryCategory);
        var root = boundaryEvent.RootElement;

        Assert.Equal(1900, root.GetProperty("EventId").GetInt32());
        Assert.Equal("Critical", root.GetProperty("LogLevel").GetString());
        Assert.Equal("Target process failed.", root.GetProperty("Message").GetString());
        var state = root.GetProperty("State");
        Assert.Equal("lifecycle", state.GetProperty("traceId").GetString());
        Assert.Equal(expectedRoute, state.GetProperty("route").GetString());
        Assert.Equal("failed", state.GetProperty("outcome").GetString());
        Assert.Equal(0, state.GetProperty("elapsedMs").GetInt32());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("catalogState").ValueKind);
        Assert.Equal(expectedReason, state.GetProperty("reason").GetString());
    }

    private static JsonDocument ParseJsonLine(string line)
    {
        try
        {
            return JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            Assert.Fail("The target process wrote a non-JSON output line.");
            throw;
        }
    }

    private sealed record ProcessResult(
        int ExitCode,
        string StandardOutput,
        string StandardError);
}
