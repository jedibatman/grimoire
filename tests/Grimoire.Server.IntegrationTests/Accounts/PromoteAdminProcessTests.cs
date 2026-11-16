using System.Diagnostics;
using System.Text.Json;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// Runs the built server as <c>promote-admin</c>, the way an operator does, with only
/// the web-role connection configured, and reads its console output. Every line is a
/// structured event; none carries the email, the connection password, or a stack trace.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class PromoteAdminProcessTests(PostgreSqlFixture fixture)
{
    private const string Email = "process.owner-7d2e@example.test";
    private const string ProcessBoundaryCategory = "Grimoire.Server.ProcessBoundary";
    private const string ConnectionSecret = "connection-secret-61b3fa";
    private static readonly Guid UserId = Guid.Parse("60000000-0000-0000-0000-000000000006");

    [Fact]
    public async Task PromotesAnExistingConfirmedUserAndReportsOnlyItsIdentifier()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken);

        var result = await RunAsync(fixture.TargetWebConnectionString, cancellationToken, "--email", Email.ToUpperInvariant());

        Assert.Equal(0, result.ExitCode);
        AssertRedacted(result, fixture.TargetWebConnectionString);
        var state = AssertPromotionEvent(result, "Information");
        Assert.Equal("promoted", state.GetProperty("outcome").GetString());
        Assert.Equal(UserId, state.GetProperty("userId").GetGuid());
        Assert.True(await fixture.ScalarTargetAdminAsync<bool>(
            $"SELECT is_admin FROM public.users WHERE id = '{UserId}'",
            cancellationToken));
    }

    [Theory]
    [InlineData("nobody@example.test", true)]
    [InlineData(Email, false)]
    public async Task UnknownOrUnconfirmedUserChangesNothingAndExitsTwo(string email, bool confirmed)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken, confirmed: confirmed);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var result = await RunAsync(fixture.TargetWebConnectionString, cancellationToken, $"--email={email}");

        Assert.Equal(2, result.ExitCode);
        AssertRedacted(result, fixture.TargetWebConnectionString, email);
        var state = AssertPromotionEvent(result, "Warning");
        Assert.Equal("user_not_found", state.GetProperty("outcome").GetString());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("userId").ValueKind);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>A database without a marker is refused before anything is written.</summary>
    [Fact]
    public async Task RefusedGuardExitsOneWithARedactedFailureAndNoChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var result = await RunAsync(fixture.TargetWebConnectionString, cancellationToken, "--email", Email);

        AssertFailure(result, "target_database_refused", fixture.TargetWebConnectionString);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task UnreachableDatabaseFailsWithThePromotionReason()
    {
        var unreachable =
            $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";

        var result = await RunAsync(unreachable, TestContext.Current.CancellationToken, "--email", Email);

        AssertFailure(result, "target_promotion_failed", unreachable);
    }

    [Theory]
    [InlineData]
    [InlineData("--email")]
    [InlineData("--email", Email, "--email", Email)]
    public async Task MissingOrRepeatedEmailIsAConfigurationError(params string[] arguments)
    {
        var unreachable =
            $"Host=127.0.0.1;Port=1;Database=grimoire_secret;Username=secret_user;Password={ConnectionSecret};Timeout=1;Command Timeout=1";

        var result = await RunAsync(unreachable, TestContext.Current.CancellationToken, arguments);

        AssertFailure(result, "target_configuration_invalid", unreachable);
    }

    private static JsonElement AssertPromotionEvent(ProcessResult result, string level)
    {
        var promotion = Assert.Single(
            ParseEvents(result),
            static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() == 1412);
        Assert.Equal(level, promotion.RootElement.GetProperty("LogLevel").GetString());
        var state = promotion.RootElement.GetProperty("State").Clone();
        Assert.Equal("promote_admin", state.GetProperty("route").GetString());
        Assert.DoesNotContain(
            ParseEvents(result),
            static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() == 1900);
        return state;
    }

    private static void AssertFailure(ProcessResult result, string reason, string connectionString)
    {
        Assert.Equal(1, result.ExitCode);
        AssertRedacted(result, connectionString);
        var boundary = Assert.Single(
            ParseEvents(result),
            static parsed => parsed.RootElement.TryGetProperty("Category", out var category) &&
                category.GetString() == ProcessBoundaryCategory);
        Assert.Equal(1900, boundary.RootElement.GetProperty("EventId").GetInt32());
        var state = boundary.RootElement.GetProperty("State");
        Assert.Equal("promote_admin", state.GetProperty("route").GetString());
        Assert.Equal("failed", state.GetProperty("outcome").GetString());
        Assert.Equal(reason, state.GetProperty("reason").GetString());
        Assert.DoesNotContain(
            ParseEvents(result),
            static parsed => parsed.RootElement.GetProperty("EventId").GetInt32() == 1412);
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
                    Assert.Fail("The target process wrote a non-JSON output line.");
                    throw;
                }
            })
            .ToArray();
    }

    private static async Task<ProcessResult> RunAsync(
        string platformConnectionString,
        CancellationToken cancellationToken,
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
        startInfo.ArgumentList.Add("promote-admin");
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
        startInfo.Environment["ConnectionStrings__LegacyCatalog"] = string.Empty;
        startInfo.Environment["ConnectionStrings__LegacyIdentityInspection"] = string.Empty;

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

    private sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError);
}
