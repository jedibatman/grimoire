using Quartz;

namespace Grimoire.Server.OperationsSpikeHost;

/// <summary>
/// Runs one started scheduler until the process is killed. It reads the web-role
/// connection from <c>GRIMOIRE_SPIKE_CONNECTION</c> and its instance id from
/// <c>GRIMOIRE_SPIKE_INSTANCE</c>, checks in every second, and prints <c>started</c>
/// once the scheduler runs. The test holds the child's standard input open; when it
/// closes, because the test process ended without killing the child, the child exits
/// rather than outliving it.
/// </summary>
public static class SpikeHostProgram
{
    public static async Task<int> Main()
    {
        var connectionString = Environment.GetEnvironmentVariable("GRIMOIRE_SPIKE_CONNECTION");
        var instanceId = Environment.GetEnvironmentVariable("GRIMOIRE_SPIKE_INSTANCE");
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(instanceId))
        {
            await Console.Error.WriteLineAsync("GRIMOIRE_SPIKE_CONNECTION and GRIMOIRE_SPIKE_INSTANCE are required.");
            return 2;
        }

        var factory = SpikeSchedulers.Build(
            connectionString,
            instanceId,
            new SpikeProbe(),
            static clustering =>
            {
                clustering.CheckinInterval = TimeSpan.FromSeconds(1);
                clustering.CheckinMisfireThreshold = TimeSpan.FromSeconds(1);
            });
        var scheduler = await factory.GetScheduler();
        await scheduler.Start();
        await Console.Out.WriteLineAsync("started");
        await Console.Out.FlushAsync();

        // Killed with SIGKILL by the test; nothing here ever shuts the scheduler down.
        // The test never writes to standard input, so this waits until it closes, which
        // means the test process is gone: then exit too.
        await Console.In.ReadToEndAsync();
        return 0;
    }
}
