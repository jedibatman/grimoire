using System.Diagnostics;
using System.Text.Json;

namespace Grimoire.Server.IntegrationTests.LegacyIdentity;

/// <summary>
/// Runs the built server as <c>inspect-legacy-identity</c>, the way an operator does,
/// and reads its console output.
/// </summary>
[Collection(LegacyIdentityTestGroup.Name)]
public sealed class LegacyIdentityInspectionProcessTests(LegacyIdentityFixture fixture)
{
    private const string PlatformSecret = "platform-secret-5be0c1";
    private const string ProcessBoundaryCategory = "Grimoire.Server.ProcessBoundary";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ProcessPrintsOneRedactedEventWithoutAPlatformConnection(bool unreachablePlatform)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.Matching, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);

        // Blank removes the checked-in Platform default. The unreachable value would
        // fail the run if the mode ever opened it.
        var platform = unreachablePlatform
            ? $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={PlatformSecret};Timeout=1"
            : string.Empty;
        var result = await RunServerAsync(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings__Platform"] = platform,
                ["ConnectionStrings__PlatformMigrations"] = string.Empty,
                ["ConnectionStrings__LegacyCatalog"] = string.Empty,
                ["ConnectionStrings__LegacyIdentityInspection"] = fixture.ReaderConnectionString
            },
            cancellationToken);

        Assert.Equal(0, result.ExitCode);
        using var inspected = AssertSingleEvent(result);
        var root = inspected.RootElement;
        Assert.Equal(1310, root.GetProperty("EventId").GetInt32());
        Assert.Equal("Information", root.GetProperty("LogLevel").GetString());
        Assert.Equal(LegacyIdentityInspectionTests.RunnerCategory, root.GetProperty("Category").GetString());
        var state = root.GetProperty("State");
        Assert.Equal("lifecycle", state.GetProperty("traceId").GetString());
        Assert.Equal("inspect_legacy_identity", state.GetProperty("route").GetString());
        Assert.Equal("matched", state.GetProperty("outcome").GetString());
        Assert.Equal("v1", state.GetProperty("manifestVersion").GetString());
        Assert.Equal(7, state.GetProperty("users").GetInt64());
        Assert.Equal(1, state.GetProperty("administrators").GetInt64());
        Assert.Equal(2, state.GetProperty("otherPasswords").GetInt64());
        AssertRedacted(result);

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task ProcessExitsTwoOnAMismatchedShape()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacyIdentityVariant.ExtraColumn, cancellationToken);
        var before = await fixture.CaptureSnapshotAsync(cancellationToken);

        var result = await RunServerAsync(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings__Platform"] = string.Empty,
                ["ConnectionStrings__LegacyIdentityInspection"] = fixture.ReaderConnectionString
            },
            cancellationToken);

        Assert.Equal(2, result.ExitCode);
        using var inspected = AssertSingleEvent(result);
        var state = inspected.RootElement.GetProperty("State");
        Assert.Equal("Warning", inspected.RootElement.GetProperty("LogLevel").GetString());
        Assert.Equal("mismatched", state.GetProperty("outcome").GetString());
        Assert.Equal("column", state.GetProperty("objectClass").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("users").ValueKind);
        AssertRedacted(result);

        Assert.Equal(before, await fixture.CaptureSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task ProcessWithoutTheInspectionConnectionFailsWithARedactedReason()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        var result = await RunServerAsync(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings__Platform"] = string.Empty,
                ["ConnectionStrings__LegacyIdentityInspection"] = string.Empty
            },
            cancellationToken);

        Assert.Equal(1, result.ExitCode);
        using var failure = AssertSingleEvent(result);
        var root = failure.RootElement;
        Assert.Equal(ProcessBoundaryCategory, root.GetProperty("Category").GetString());
        Assert.Equal(1900, root.GetProperty("EventId").GetInt32());
        var state = root.GetProperty("State");
        Assert.Equal("inspect_legacy_identity", state.GetProperty("route").GetString());
        Assert.Equal("target_inspection_failed", state.GetProperty("reason").GetString());
        AssertRedacted(result);
    }

    private static void AssertRedacted(ProcessResult result)
    {
        var combined = $"{result.StandardOutput}\n{result.StandardError}";

        foreach (var secret in LegacyIdentityFixture.Secrets.Append(PlatformSecret))
        {
            Assert.DoesNotContain(secret, combined, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain(LegacyIdentityFixture.Database, combined, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Unhandled exception", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", combined, StringComparison.Ordinal);
    }

    private static JsonDocument AssertSingleEvent(ProcessResult result)
    {
        var lines = $"{result.StandardOutput}\n{result.StandardError}"
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = Assert.Single(lines);

        try
        {
            return JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            Assert.Fail("The inspection process wrote a non-JSON output line.");
            throw;
        }
    }

    private static async Task<ProcessResult> RunServerAsync(
        IReadOnlyDictionary<string, string?> environment,
        CancellationToken cancellationToken)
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
        startInfo.ArgumentList.Add("inspect-legacy-identity");
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Target process could not be started.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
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

        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private sealed record ProcessResult(
        int ExitCode,
        string StandardOutput,
        string StandardError);
}
