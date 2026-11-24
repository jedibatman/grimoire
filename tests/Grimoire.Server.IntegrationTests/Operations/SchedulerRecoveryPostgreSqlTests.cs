using System.Diagnostics;
using System.Text;
using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The spike's Recovery check, with the spike's test-only runner
/// (<see cref="SpikeQueuedJobRunner"/>) standing in for the per-queue runner:
/// <list type="number">
/// <item>a scheduler process killed with SIGKILL mid-execution has its
/// <c>RequestsRecovery</c> job re-fired, recovering, by the next instance;</item>
/// <item>a graceful stop under <c>ShutdownJobInterruption.Always</c> makes the runner write
/// nothing and rethrow, Quartz stores the recovery firing, and the next start's recovering
/// fire records <c>worker stopped during attempt N</c>;</item>
/// <item>the runner's own attempt timeout records an ordinary attempt failure instead,
/// with no recovery firing.</item>
/// </list>
/// </summary>
[Collection(OperationsPostgreSqlTestGroup.Name)]
public sealed class SchedulerRecoveryPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private const string StoppedAttemptOne = "worker stopped during attempt 1";
    private static readonly TimeSpan LongTimeout = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task KilledSchedulerProcessHasItsRecoverableFiringRefiredAsRecoveringByTheNextInstance()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();
        var jobId = await OperationsSpikeDatabase.InsertJobAsync(fixture.WebConnectionString, "spike.killed", cancellationToken);
        await using (var webFactory = SpikeSchedulers.Build(fixture.WebConnectionString, "web-recovery", probe))
        {
            var web = await webFactory.GetScheduler(cancellationToken);
            var job = OperationsSpikeDatabase.QueueJob("queue-killed");
            await web.ScheduleJob(
                job,
                OperationsSpikeDatabase.AttemptTrigger(job, jobId, 1, LongTimeout, DateTimeOffset.UtcNow),
                cancellationToken: cancellationToken);
        }

        using var child = StartChildScheduler("node-killed");
        var claimed = await OperationsSpikeDatabase.WaitForJobAsync(
            fixture.AdminConnectionString,
            jobId,
            static row => row is { State: "executing", AttemptedBy: "node-killed" },
            TimeSpan.FromSeconds(60),
            cancellationToken,
            child.Describe);
        Assert.Equal(1, claimed.Attempt);
        Assert.Equal(1, await OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.AdminConnectionString,
            """
            SELECT count(*) FROM grimoire_operations.qrtz_fired_triggers
            WHERE sched_name = 'grimoire' AND instance_name = 'node-killed'
              AND trigger_name = @trigger AND state = 'EXECUTING' AND requests_recovery
            """,
            cancellationToken,
            ("trigger", $"job-{jobId}-1")));

        // The reconciler matches a claim to its fired-trigger row: the runner
        // stored context.FireInstanceId, which is that row's entry_id.
        Assert.NotNull(claimed.FireInstanceId);
        Assert.Equal(claimed.FireInstanceId, await OperationsSpikeDatabase.ScalarAsync<string>(
            fixture.AdminConnectionString,
            """
            SELECT entry_id FROM grimoire_operations.qrtz_fired_triggers
            WHERE sched_name = 'grimoire' AND instance_name = 'node-killed'
              AND trigger_name = @trigger AND state = 'EXECUTING'
            """,
            cancellationToken,
            ("trigger", $"job-{jobId}-1")));
        output.WriteLine($"claimed fire instance {claimed.FireInstanceId} matches the executing fired-trigger entry_id");

        // SIGKILL: no shutdown hook, no check-out, the fired-trigger row stays behind.
        child.Process.Kill();
        await child.Process.WaitForExitAsync(cancellationToken);
        output.WriteLine($"child killed, exit code {child.Process.ExitCode}");

        await using var survivorFactory = SpikeSchedulers.Build(
            fixture.WebConnectionString,
            "node-survivor",
            probe,
            static clustering =>
            {
                clustering.CheckinInterval = TimeSpan.FromSeconds(1);
                clustering.CheckinMisfireThreshold = TimeSpan.FromSeconds(1);
            });
        var survivor = await survivorFactory.GetScheduler(cancellationToken);
        await survivor.Start(cancellationToken);

        var events = await probe.WaitForAsync(
            static items => items.Any(static item => item.Kind == "recovered_stopped_attempt"),
            TimeSpan.FromSeconds(30),
            cancellationToken);
        var recovered = Assert.Single(events, static item => item.Kind == "recovered_stopped_attempt");
        output.WriteLine($"recovering fire {recovered.TriggerName} on {recovered.InstanceId}, recovering {recovered.RecoveringTriggerName}");
        Assert.True(recovered.Recovering);
        Assert.Equal("node-survivor", recovered.InstanceId);
        Assert.Equal($"job-{jobId}-1", recovered.RecoveringTriggerName);

        var row = await OperationsSpikeDatabase.ReadJobAsync(fixture.AdminConnectionString, jobId, cancellationToken);
        Assert.NotNull(row);
        Assert.Equal("retryable", row.State);
        Assert.Equal(1, row.Attempt);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal(0, await OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.AdminConnectionString,
            "SELECT count(*) FROM grimoire_operations.qrtz_fired_triggers WHERE instance_name = 'node-killed'",
            cancellationToken));

        await survivor.Shutdown(true, cancellationToken);
    }

    [Fact]
    public async Task GracefulStopWritesNothingAndTheNextStartRecordsTheStoppedAttempt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();
        var jobId = await OperationsSpikeDatabase.InsertJobAsync(fixture.WebConnectionString, "spike.stopped", cancellationToken);

        await using (var stoppingFactory = SpikeSchedulers.Build(fixture.WebConnectionString, "node-stopping", probe))
        {
            var stopping = await stoppingFactory.GetScheduler(cancellationToken);
            await stopping.Start(cancellationToken);
            var job = OperationsSpikeDatabase.QueueJob("queue-stopped");
            await stopping.ScheduleJob(
                job,
                OperationsSpikeDatabase.AttemptTrigger(job, jobId, 1, LongTimeout, DateTimeOffset.UtcNow),
                cancellationToken: cancellationToken);
            await probe.WaitForAsync(
                static items => items.Any(static item => item.Kind == "claimed"),
                TimeSpan.FromSeconds(20),
                cancellationToken);

            var stopwatch = Stopwatch.StartNew();
            await stopping.Shutdown(true, cancellationToken);
            output.WriteLine($"graceful shutdown took {stopwatch.ElapsedMilliseconds} ms");
        }

        Assert.Contains(probe.Events, static item => item.Kind == "shutdown_rethrown");
        var stopped = await OperationsSpikeDatabase.ReadJobAsync(fixture.AdminConnectionString, jobId, cancellationToken);
        Assert.NotNull(stopped);
        Assert.Equal("executing", stopped.State);
        Assert.Equal(1, stopped.Attempt);
        Assert.Empty(stopped.Errors);
        Assert.Equal("node-stopping", stopped.AttemptedBy);
        Assert.Equal(1, await RecoveryTriggerCountAsync(cancellationToken));

        await using var restartedFactory = SpikeSchedulers.Build(fixture.WebConnectionString, "node-restarted", probe);
        var restarted = await restartedFactory.GetScheduler(cancellationToken);
        await restarted.Start(cancellationToken);
        var events = await probe.WaitForAsync(
            static items => items.Any(static item => item.Kind == "recovered_stopped_attempt"),
            TimeSpan.FromSeconds(20),
            cancellationToken);

        var recovered = Assert.Single(events, static item => item.Kind == "recovered_stopped_attempt");
        Assert.True(recovered.Recovering);
        Assert.Equal("node-restarted", recovered.InstanceId);
        Assert.Equal($"job-{jobId}-1", recovered.RecoveringTriggerName);
        Assert.Single(probe.Events, static item => item.Kind == "claimed");

        var row = await OperationsSpikeDatabase.ReadJobAsync(fixture.AdminConnectionString, jobId, cancellationToken);
        Assert.NotNull(row);
        Assert.Equal("retryable", row.State);
        Assert.Equal(1, row.Attempt);
        Assert.Equal([StoppedAttemptOne], row.Errors);
        Assert.Equal(0, await RecoveryTriggerCountSettledAsync(cancellationToken));

        await restarted.Shutdown(true, cancellationToken);
    }

    [Fact]
    public async Task OwnAttemptTimeoutRecordsAnOrdinaryFailureAndNoRecoveryFiring()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();
        var jobId = await OperationsSpikeDatabase.InsertJobAsync(fixture.WebConnectionString, "spike.timeout", cancellationToken);

        await using var factory = SpikeSchedulers.Build(fixture.WebConnectionString, "node-timeout", probe);
        var scheduler = await factory.GetScheduler(cancellationToken);
        await scheduler.Start(cancellationToken);
        var job = OperationsSpikeDatabase.QueueJob("queue-timeout");

        // The one-hour CancelAfter, shortened to one second.
        await scheduler.ScheduleJob(
            job,
            OperationsSpikeDatabase.AttemptTrigger(job, jobId, 1, TimeSpan.FromSeconds(1), DateTimeOffset.UtcNow),
            cancellationToken: cancellationToken);
        await probe.WaitForAsync(
            static items => items.Any(static item => item.Kind.StartsWith("timed_out", StringComparison.Ordinal)),
            TimeSpan.FromSeconds(20),
            cancellationToken);
        await scheduler.Shutdown(true, cancellationToken);

        Assert.Single(probe.Events, static item => item.Kind == "timed_out");
        Assert.DoesNotContain(probe.Events, static item => item.Kind == "shutdown_rethrown" || item.Recovering);
        var row = await OperationsSpikeDatabase.ReadJobAsync(fixture.AdminConnectionString, jobId, cancellationToken);
        Assert.NotNull(row);
        Assert.Equal("retryable", row.State);
        Assert.Equal(1, row.Attempt);
        Assert.Equal(["attempt timed out"], row.Errors);
        Assert.Equal(0, await RecoveryTriggerCountAsync(cancellationToken));
    }

    /// <summary>
    /// Quartz removes a fired recovery trigger only after its job finishes, which can be just
    /// after the job reports, so poll briefly for the count to reach zero.
    /// </summary>
    private async Task<long> RecoveryTriggerCountSettledAsync(CancellationToken cancellationToken)
    {
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(20);
        while (true)
        {
            var count = await RecoveryTriggerCountAsync(cancellationToken);
            if (count == 0 || DateTimeOffset.UtcNow >= deadline)
            {
                return count;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }

    private Task<long> RecoveryTriggerCountAsync(CancellationToken cancellationToken)
    {
        return OperationsSpikeDatabase.ScalarAsync<long>(
            fixture.AdminConnectionString,
            $"SELECT count(*) FROM grimoire_operations.qrtz_triggers WHERE sched_name = 'grimoire' AND trigger_group = '{SchedulerConstants.DefaultRecoveryGroup}'",
            cancellationToken);
    }

    /// <summary>
    /// Starts <c>Grimoire.Server.OperationsSpikeHost</c>, built beside this assembly, as a
    /// separate <c>dotnet</c> process running one started scheduler on the web role.
    /// </summary>
    private ChildScheduler StartChildScheduler(string instanceId)
    {
        var directory = Path.GetDirectoryName(typeof(SpikeHostProgram).Assembly.Location)
            ?? throw new InvalidOperationException("The spike host directory is unavailable.");
        var startInfo = new ProcessStartInfo
        {
            FileName = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet",
            WorkingDirectory = directory,
            // Held open and never written: the child exits at end-of-file, so it cannot
            // outlive a test process that dies before disposing it.
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add(typeof(SpikeHostProgram).Assembly.Location);
        startInfo.Environment["GRIMOIRE_SPIKE_CONNECTION"] = fixture.WebConnectionString;
        startInfo.Environment["GRIMOIRE_SPIKE_INSTANCE"] = instanceId;

        var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("The spike scheduler process could not be started.");
        return new ChildScheduler(process);
    }

    private sealed class ChildScheduler : IDisposable
    {
        private readonly StringBuilder _output = new();

        public ChildScheduler(Process process)
        {
            Process = process;
            process.OutputDataReceived += (_, line) => Append(line.Data);
            process.ErrorDataReceived += (_, line) => Append(line.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        public Process Process { get; }

        public string Describe()
        {
            lock (_output)
            {
                return $"Child exited: {Process.HasExited}. Output: {_output}";
            }
        }

        public void Dispose()
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit();
            }

            Process.Dispose();
        }

        private void Append(string? line)
        {
            if (line is null)
            {
                return;
            }

            lock (_output)
            {
                _output.AppendLine(line);
            }
        }
    }
}
