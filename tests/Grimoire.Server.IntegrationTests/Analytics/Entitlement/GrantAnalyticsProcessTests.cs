using System.Diagnostics;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>
/// Runs the built server as <c>grant-analytics</c>, the way an operator does, with only the
/// web-role connection configured, and reads its console output: exit <c>0</c> when granted
/// and again when already premium, <c>2</c> for no such user, and <c>1</c> with a
/// <c>1900</c> failure for a guard refusal, an unreachable database, or a usage error. Every
/// line is a structured event; none carries the email, the connection password, or a stack
/// trace.
/// </summary>
[Collection(AnalyticsEntitlementPostgreSqlTestGroup.Name)]
public sealed class GrantAnalyticsProcessTests(PostgreSqlFixture fixture)
{
    private const string Email = "process.grant-5c8e@example.test";
    private const string ProcessBoundaryCategory = "Grimoire.Server.ProcessBoundary";
    private const string ConnectionSecret = "connection-secret-93d0ab";
    private static readonly Guid UserId = Guid.Parse("70000000-0000-0000-0000-000000000070");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static string Unreachable =>
        $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";

    [Fact]
    public async Task GrantsAnUnconfirmedUserThenExitsZeroUnchanged()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation, confirmed: false);

        var granted = await RunAsync(fixture.WebConnectionString, "--email", Email.ToUpperInvariant());

        Assert.Equal(0, granted.ExitCode);
        AssertRedacted(granted, fixture.WebConnectionString);
        var state = AssertGrantEvent(granted, 2070, "Information");
        Assert.Equal("granted", state.GetProperty("outcome").GetString());
        Assert.Equal(UserId, state.GetProperty("userId").GetGuid());
        Assert.Equal("premium", await fixture.ScalarAdminAsync<string>(
            $"SELECT product_tier FROM public.users WHERE id = '{UserId}'",
            Cancellation));

        var before = await fixture.DumpDatabaseAsync(Cancellation);
        var unchanged = await RunAsync(fixture.WebConnectionString, $"--email={Email}");

        Assert.Equal(0, unchanged.ExitCode);
        AssertRedacted(unchanged, fixture.WebConnectionString);
        var rerun = AssertGrantEvent(unchanged, 2071, "Information");
        Assert.Equal("unchanged", rerun.GetProperty("outcome").GetString());
        Assert.Equal(UserId, rerun.GetProperty("userId").GetGuid());
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    [Fact]
    public async Task UnknownUserChangesNothingAndExitsTwo()
    {
        const string Unknown = "nobody-2b7f@example.test";
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var result = await RunAsync(fixture.WebConnectionString, "--email", Unknown);

        Assert.Equal(2, result.ExitCode);
        AssertRedacted(result, fixture.WebConnectionString, Unknown);
        var state = AssertGrantEvent(result, 2072, "Warning");
        Assert.Equal("user_not_found", state.GetProperty("outcome").GetString());
        Assert.False(state.TryGetProperty("userId", out _));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>A database without a marker is refused before anything is written.</summary>
    [Fact]
    public async Task RefusedGuardExitsOneWithARedactedFailureAndNoChange()
    {
        await fixture.ResetAsync(Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var result = await RunAsync(fixture.WebConnectionString, "--email", Email);

        AssertFailure(result, "database_refused", fixture.WebConnectionString);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    [Fact]
    public async Task UnreachableDatabaseFailsWithTheGrantReason()
    {
        var result = await RunAsync(Unreachable, "--email", Email);

        AssertFailure(result, "grant_failed", Unreachable);
    }

    [Theory]
    [InlineData]
    [InlineData("--email")]
    [InlineData("--email", Email, "--email", Email)]
    public async Task MissingOrRepeatedEmailIsAConfigurationError(params string[] arguments)
    {
        var result = await RunAsync(Unreachable, arguments);

        AssertFailure(result, "configuration_invalid", Unreachable);
    }

    private static JsonElement AssertGrantEvent(ProcessResult result, int eventId, string level)
    {
        var events = ParseEvents(result);
        var grant = Assert.Single(events, parsed => parsed.RootElement.GetProperty("EventId").GetInt32() == eventId);
        Assert.Single(events, static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() is >= 2070 and <= 2079);
        Assert.Equal(level, grant.RootElement.GetProperty("LogLevel").GetString());
        var state = grant.RootElement.GetProperty("State").Clone();
        Assert.Equal("grant_analytics", state.GetProperty("route").GetString());
        Assert.DoesNotContain(events, static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() == 1900);
        return state;
    }

    private static void AssertFailure(ProcessResult result, string reason, string connectionString)
    {
        Assert.Equal(1, result.ExitCode);
        AssertRedacted(result, connectionString);
        var events = ParseEvents(result);
        var boundary = Assert.Single(
            events,
            static parsed => parsed.RootElement.TryGetProperty("Category", out var category) &&
                category.GetString() == ProcessBoundaryCategory);
        Assert.Equal(1900, boundary.RootElement.GetProperty("EventId").GetInt32());
        var state = boundary.RootElement.GetProperty("State");
        Assert.Equal("grant_analytics", state.GetProperty("route").GetString());
        Assert.Equal("failed", state.GetProperty("outcome").GetString());
        Assert.Equal(reason, state.GetProperty("reason").GetString());
        Assert.DoesNotContain(events, static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() is >= 2070 and <= 2079);
    }

    private static void AssertRedacted(ProcessResult result, string connectionString, string email = Email)
    {
        var combined = $"{result.StandardOutput}\n{result.StandardError}";
        var password = new NpgsqlConnectionStringBuilder(connectionString).Password!;
        Assert.DoesNotContain(password, combined, StringComparison.Ordinal);
        Assert.DoesNotContain(email, combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Unhandled exception", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StackTrace", combined, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(" at ", combined, StringComparison.Ordinal);
        Assert.DoesNotContain("Password=", combined, StringComparison.OrdinalIgnoreCase);
        _ = ParseEvents(result);
    }

    /// <summary>Every output line, parsed; a raw exception or stack trace would not parse.</summary>
    private static JsonDocument[] ParseEvents(ProcessResult result)
    {
        return $"{result.StandardOutput}\n{result.StandardError}"
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(static line =>
            {
                try
                {
                    return JsonDocument.Parse(line);
                }
                catch (JsonException)
                {
                    Assert.Fail("The server process wrote a non-JSON output line.");
                    throw;
                }
            })
            .ToArray();
    }

    private static async Task<ProcessResult> RunAsync(string platformConnectionString, params string[] arguments)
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
        startInfo.ArgumentList.Add("grant-analytics");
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
}
