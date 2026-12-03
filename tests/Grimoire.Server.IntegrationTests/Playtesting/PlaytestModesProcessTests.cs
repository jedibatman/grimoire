using System.Diagnostics;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.IntegrationTests.Playtesting.Commands;
using static Grimoire.Server.IntegrationTests.Playtesting.Commands.PlaytestCommandsTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting;

/// <summary>
/// Runs the built server as <c>rules-ingest</c>, <c>banlist-ingest</c>, and
/// <c>playtest-coverage</c>, the way the operator wrapper does, with only the web-role
/// connection configured: the composition root hands each mode its own arguments, a usage
/// error exits <c>2</c> before any database work, an unmarked database exits <c>3</c> with
/// nothing written, and a stored ruleset exits <c>0</c>. Logs go to stderr, so stdout carries
/// only the command's own output.
/// </summary>
[Collection(PlaytestCommandsPostgreSqlTestGroup.Name)]
public sealed class PlaytestModesProcessTests(PostgreSqlFixture fixture)
{
    private const string ProcessBoundaryEvent = "1900";
    private const string SupportManifestLoadedEvent = "1500";
    private const string ConnectionSecret = "connection-secret-5e21c7";

    private static string Unreachable =>
        $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";

    public static TheoryData<string, string[]> UsageErrors() => new()
    {
        { "rules-ingest", ["--file", "secret-one.txt", "--file", "secret-two.txt"] },
        { "banlist-ingest", ["--unknown-flag=secret-value"] },
        { "playtest-coverage", ["--commander-catalog", "--user-email", "secret@example.test"] }
    };

    public static TheoryData<string, string[]> ValidRequests() => new()
    {
        { "rules-ingest", ["--file", "rules.txt"] },
        { "banlist-ingest", ["--file", "banlist.json"] },
        { "playtest-coverage", ["--commander-catalog"] }
    };

    /// <summary>
    /// The database is unreachable, so only a parse that happens before any database work can
    /// answer: exit <c>2</c>, one usage line naming the command and no value, and empty stdout.
    /// For <c>playtest-coverage</c> the composition root loads the support manifest from the
    /// seed directory before it invokes the mode, so that load logs one event beside the usage
    /// line; no other mode logs any event.
    /// </summary>
    [Theory]
    [MemberData(nameof(UsageErrors))]
    public async Task AUsageErrorExitsTwoBeforeAnyDatabaseWork(string mode, string[] arguments)
    {
        using var imports = new TemporaryDirectory();

        var result = await RunAsync(mode, Unreachable, imports.Path, arguments);

        Assert.Equal(2, result.ExitCode);
        Assert.Empty(result.StandardOutput);
        var lines = result.StandardError.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        // The console logger writes events from its own queue, so the manifest event and the
        // usage line may reach stderr in either order.
        var usage = Assert.Single(lines, line => line.StartsWith(mode, StringComparison.Ordinal));
        string[] events = mode == "playtest-coverage" ? [SupportManifestLoadedEvent] : [];
        Assert.Equal(events, lines.Where(line => !ReferenceEquals(line, usage)).Select(EventIdOf));
        Assert.DoesNotContain("secret", result.StandardError, StringComparison.OrdinalIgnoreCase);
        AssertNoCrash(result);
    }

    /// <summary>
    /// A valid request against a database with no marker is refused by the mode's one-shot
    /// guard: exit <c>3</c>, empty stdout, and the database dump unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(ValidRequests))]
    public async Task AnUnmarkedDatabaseExitsThreeAndWritesNothing(string mode, string[] arguments)
    {
        await fixture.ResetAsync(Cancellation);
        using var imports = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(imports.Path, "rules.txt"), RulesFixture);
        File.WriteAllText(
            Path.Combine(imports.Path, "banlist.json"),
            """{"format": "commander", "entries": [{"sourceName": "Missing Relic"}]}""");
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var result = await RunAsync(mode, fixture.WebConnectionString, imports.Path, arguments);

        Assert.Equal(3, result.ExitCode);
        Assert.Empty(result.StandardOutput);
        AssertNoCrash(result);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>
    /// <c>rules-ingest</c> reads the configured import directory and stores one completed
    /// ruleset; stdout holds only its summary, never a log event.
    /// </summary>
    [Fact]
    public async Task RulesIngestStoresAFileFromTheImportDirectory()
    {
        await ResetAndMigrateAsync(fixture);
        using var imports = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(imports.Path, "rules.txt"), RulesFixture);

        var result = await RunAsync("rules-ingest", fixture.WebConnectionString, imports.Path, "--file", "rules.txt");

        Assert.Equal(0, result.ExitCode);
        Assert.NotEmpty(result.StandardOutput);
        Assert.DoesNotContain("\"EventId\"", result.StandardOutput, StringComparison.Ordinal);
        Assert.Contains("\"EventId\":2180", result.StandardError, StringComparison.Ordinal);
        AssertNoCrash(result);
        Assert.Equal(new long[] { 1, 5, 5, 0, 0 }, await CountsAsync(fixture));
    }

    private static void AssertNoCrash(ProcessResult result)
    {
        var combined = $"{result.StandardOutput}\n{result.StandardError}";
        Assert.DoesNotContain("Unhandled exception", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StackTrace", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(ConnectionSecret, combined, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", combined, StringComparison.OrdinalIgnoreCase);
        foreach (var line in combined.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!line.StartsWith('{'))
            {
                continue;
            }

            using var parsed = JsonDocument.Parse(line);
            Assert.NotEqual(ProcessBoundaryEvent, parsed.RootElement.GetProperty("EventId").GetRawText());
        }
    }

    private static string EventIdOf(string line)
    {
        using var parsed = JsonDocument.Parse(line);
        return parsed.RootElement.GetProperty("EventId").GetRawText();
    }

    private static async Task<ProcessResult> RunAsync(
        string mode,
        string platformConnectionString,
        string importDirectory,
        params string[] arguments)
    {
        var serverAssembly = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = Path.GetDirectoryName(serverAssembly)
                ?? throw new InvalidOperationException("Server assembly directory is unavailable."),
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

        // Only the web role: the checked-in defaults and any developer shell export are
        // replaced or blanked, so the run cannot reach another database or role.
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ConnectionStrings__Platform"] = platformConnectionString;
        startInfo.Environment["ConnectionStrings__PlatformMigrations"] = string.Empty;
        startInfo.Environment["Playtesting__ImportDirectory"] = importDirectory;

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Server process could not be started.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync(Cancellation);
        var stderrTask = process.StandardError.ReadToEndAsync(Cancellation);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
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

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("grimoire-playtest-modes-").FullName;

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
