using System.Diagnostics;
using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

public sealed class TargetProcessFailureBoundaryTests
{
    private const string ConfigurationSecret = "configuration-secret-c9218f";
    private const string ConnectionSecret = "connection-secret-a19d7e";
    private const string ProcessBoundaryCategory = "Grimoire.Server.ProcessBoundary";

    private const string UnreachableConnection =
        $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";

    /// <summary>
    /// The removed bootstrap principal's settings refuse startup in every environment and
    /// in every runtime mode, the read-only <c>inspect-legacy-identity</c> and
    /// <c>migrate --print-target-identity</c> branches included, and the refusal never
    /// echoes a configured value.
    /// </summary>
    [Theory]
    [InlineData("web", "web", "Production", "")]
    [InlineData("web", "web", "Development", "")]
    [InlineData("migrate", "migrate", "Development", "")]
    [InlineData("migrate", "migrate", "Production", "--print-target-identity")]
    [InlineData("inspect-legacy", "inspect_legacy", "Production", "")]
    [InlineData("inspect-legacy-identity", "inspect_legacy_identity", "Production", "")]
    public async Task RetiredBootstrapPrincipalRefusalIsRedacted(
        string mode,
        string expectedRoute,
        string environment,
        string flag)
    {
        var result = await RunServerAsync(
            mode,
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = environment,
                ["ASPNETCORE_ENVIRONMENT"] = environment,
                ["Target__BootstrapPrincipal__Enabled"] = "true",
                ["Target__BootstrapPrincipal__Subject"] = ConfigurationSecret,
                // Pinned to an unreachable port so the run never reaches a developer's
                // database through appsettings.json, even if validation moved later.
                ["ConnectionStrings__Platform"] = UnreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = UnreachableConnection,
                ["ConnectionStrings__LegacyCatalog"] = UnreachableConnection,
                ["ConnectionStrings__LegacyIdentityInspection"] = UnreachableConnection,
                ["Target__Platform__WebRole"] = "grimoire_web"
            },
            flag.Length == 0 ? [] : [flag]);

        AssertFailure(
            result,
            expectedRoute,
            expectedReason: "target_configuration_invalid",
            ConfigurationSecret);
    }

    /// <summary>
    /// The Development-only mail preview and an unusable issuer each refuse web startup
    /// outside their rules, without echoing the configured value.
    /// </summary>
    [Theory]
    [InlineData("Identity__MailPreview__Enabled", "true")]
    [InlineData("Identity__Issuer", "https://user:" + ConfigurationSecret + "@grimoire.example.test")]
    public async Task AccountsConfigurationRefusalIsRedacted(string key, string value)
    {
        var result = await RunServerAsync(
            "web",
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Production",
                ["ASPNETCORE_ENVIRONMENT"] = "Production",
                [key] = value,
                ["ConnectionStrings__Platform"] = UnreachableConnection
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
                ["ConnectionStrings__Platform"] = unreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = unreachableConnection,
                ["ConnectionStrings__LegacyCatalog"] = unreachableConnection,
                // Set so migrate reaches its connection, as every migrate run must.
                ["Target__Platform__WebRole"] = "grimoire_web"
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
                ["ConnectionStrings__Platform"] = unreachableConnection,
                // appsettings.json no longer carries the migrator credential; blank it in
                // case the developer's shell exports one.
                ["ConnectionStrings__PlatformMigrations"] = string.Empty,
                ["Target__Platform__WebRole"] = "grimoire_web"
            });

        AssertFailure(result, "migrate", "target_migration_connection_missing", ConnectionSecret);
    }

    /// <summary>
    /// With neither the migration connection nor the web role, the missing connection is
    /// reported: it is checked first.
    /// </summary>
    [Fact]
    public async Task MigrateWithoutTheMigrationConnectionOrTheWebRoleReportsTheConnection()
    {
        var result = await RunServerAsync(
            "migrate",
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ConnectionStrings__Platform"] = UnreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = string.Empty,
                ["Target__Platform__WebRole"] = string.Empty
            });

        AssertFailure(result, "migrate", "target_migration_connection_missing", ConnectionSecret);
    }

    /// <summary>
    /// A <c>migrate</c> flag in another mode is a configuration error, not an argument
    /// the host silently ignores, and the process opens no connection.
    /// </summary>
    [Theory]
    [InlineData("web", "web", "--adopt-existing-identity")]
    [InlineData("inspect-legacy", "inspect_legacy", "--restamp-target-marker")]
    [InlineData("inspect-legacy-identity", "inspect_legacy_identity", "--adopt-existing-identity")]
    public async Task MigrateFlagOutsideMigrateIsAConfigurationError(
        string mode,
        string expectedRoute,
        string flag)
    {
        var result = await RunServerAsync(
            mode,
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ConnectionStrings__Platform"] = UnreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = UnreachableConnection,
                ["ConnectionStrings__LegacyCatalog"] = UnreachableConnection,
                ["ConnectionStrings__LegacyIdentityInspection"] = UnreachableConnection
            },
            flag,
            "7311234567890123456:grimoire_dev");

        AssertFailure(result, expectedRoute, "target_configuration_invalid", ConnectionSecret);
        Assert.DoesNotContain("7311234567890123456", result.StandardOutput + result.StandardError, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task MigrateWithoutTheWebRoleFailsBeforeAnyStepWithItsOwnReason(string? webRole)
    {
        var unreachableConnection =
            $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";
        var result = await RunServerAsync(
            "migrate",
            new Dictionary<string, string?>
            {
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["ConnectionStrings__Platform"] = unreachableConnection,
                ["ConnectionStrings__PlatformMigrations"] = unreachableConnection,
                ["Target__Platform__WebRole"] = webRole ?? string.Empty
            });

        AssertFailure(result, "migrate", "target_migration_web_role_missing", ConnectionSecret);
    }

    private static async Task<ProcessResult> RunServerAsync(
        string mode,
        IReadOnlyDictionary<string, string?> environment,
        params string[] arguments)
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
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Target process could not be started.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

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
