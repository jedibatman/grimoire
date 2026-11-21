using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Runs the built server as <c>worker</c>, the way Compose will: it binds no HTTP address,
/// registers the declared schedules, starts the clustered scheduler once the readiness gate
/// opens, and stops cleanly on SIGTERM.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class WorkerProcessTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    [Fact]
    public async Task WorkerStartsTheSchedulerServesNoHttpAndStopsOnSigterm()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "SIGTERM is sent with kill(1).");
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var port = FreePort();

        // Every schedule the worker mode declares, so a lane that adds one needs no edit here.
        int declaredSchedules;
        await using (var declared = TargetServices.Create(TargetRuntimeMode.Worker, fixture.TargetSettings()))
        {
            declaredSchedules = declared.GetServices<JobSchedule>().Count();
        }

        Assert.True(declaredSchedules > 0);

        var serverAssembly = typeof(Program).Assembly.Location;
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = Path.GetDirectoryName(serverAssembly)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(serverAssembly);
        startInfo.ArgumentList.Add("worker");
        startInfo.Environment["DOTNET_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";
        startInfo.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
        startInfo.Environment["ConnectionStrings__Platform"] = fixture.TargetWebConnectionString;
        startInfo.Environment["ConnectionStrings__PlatformMigrations"] = string.Empty;
        startInfo.Environment["ConnectionStrings__LegacyIdentityInspection"] = string.Empty;

        var lines = new ConcurrentQueue<string>();
        using var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, line) => Enqueue(lines, line.Data);
        process.ErrorDataReceived += (_, line) => Enqueue(lines, line.Data);
        Assert.True(process.Start());
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            var started = await WaitForEventAsync(lines, 1614, TimeSpan.FromSeconds(60), cancellationToken);
            Assert.Equal(declaredSchedules, started.GetProperty("schedules").GetInt32());

            var instance = await OperationsTestDatabase.ScalarAsync<string>(
                fixture,
                "SELECT instance_name FROM grimoire_operations.qrtz_scheduler_state WHERE sched_name = 'grimoire'",
                cancellationToken);
            output.WriteLine($"worker instance {instance} checked in");
            Assert.Equal("UTC", await OperationsTestDatabase.ScalarAsync<string>(
                fixture,
                """
                SELECT c.time_zone_id FROM grimoire_operations.qrtz_cron_triggers c
                WHERE c.sched_name = 'grimoire' AND c.trigger_group = 'schedules'
                  AND c.trigger_name = 'schedule-daily-prune' AND c.cron_expression = '0 30 0 * * ?'
                """,
                cancellationToken));
            await Assert.ThrowsAnyAsync<SocketException>(async () =>
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, port, cancellationToken);
            });

            using (var kill = Process.Start("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]))
            {
                await kill!.WaitForExitAsync(cancellationToken);
            }

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(40));
            await process.WaitForExitAsync(limit.Token);
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            foreach (var line in lines)
            {
                output.WriteLine(line);
            }
        }

        Assert.All(lines, static line => JsonDocument.Parse(line).Dispose());
        Assert.DoesNotContain(lines, static line => line.Contains("Now listening", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, static line => line.Contains("\"EventId\":1900", StringComparison.Ordinal));
    }

    private static void Enqueue(ConcurrentQueue<string> lines, string? line)
    {
        if (!string.IsNullOrWhiteSpace(line))
        {
            lines.Enqueue(line);
        }
    }

    private static async Task<JsonElement> WaitForEventAsync(
        ConcurrentQueue<string> lines,
        int eventId,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            foreach (var line in lines)
            {
                using var parsed = JsonDocument.Parse(line);
                if (parsed.RootElement.TryGetProperty("EventId", out var id) && id.GetInt32() == eventId)
                {
                    return parsed.RootElement.GetProperty("State").Clone();
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), cancellationToken);
        }

        throw new TimeoutException($"The worker logged no event {eventId} within {timeout}.");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
