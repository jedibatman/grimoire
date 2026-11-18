using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The spike's Roles check (design Decision 2): in the clustered <c>grimoire</c>
/// scheduler, an unstarted web instance schedules triggers but never executes one, and
/// a started worker instance executes each trigger exactly once.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class SchedulerRolesPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private const int TriggerCount = 5;

    [Fact]
    public async Task UnstartedWebSchedulesButNeverExecutesAndOneStartedWorkerRunsEachTriggerOnce()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();
        await using var webFactory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "web-roles", probe);
        var web = await webFactory.GetScheduler(cancellationToken);

        var job = OperationsSpikeDatabase.CountingJob("roles");
        var startAt = DateTimeOffset.UtcNow.AddMilliseconds(500);
        await web.AddJob(job, cancellationToken: cancellationToken);
        for (var index = 0; index < TriggerCount; index++)
        {
            await web.ScheduleJob(
                OperationsSpikeDatabase.OneShot(job, $"roles-{index}", startAt.AddMilliseconds(100 * index)),
                cancellationToken: cancellationToken);
        }

        // Every trigger is due and nothing runs: the web instance is never started.
        await Task.Delay(TimeSpan.FromSeconds(4), cancellationToken);
        Assert.Empty(probe.Events);
        Assert.Equal(SchedulerStatus.Created, web.Status);
        Assert.Equal(TriggerCount, await OperationsSpikeDatabase.CountTriggersAsync(
            fixture.TargetAdminConnectionString, "roles-%", cancellationToken));

        await using var workerFactory = SpikeSchedulers.Build(fixture.TargetWebConnectionString, "worker-roles", probe);
        var worker = await workerFactory.GetScheduler(cancellationToken);
        await worker.Start(cancellationToken);

        await probe.WaitForAsync(static events => events.Count >= TriggerCount, TimeSpan.FromSeconds(20), cancellationToken);

        // Settle, so a duplicate fire would be counted.
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
        var executions = probe.Events;
        output.WriteLine(string.Join(Environment.NewLine, executions.Select(static item =>
            $"{item.TriggerName} on {item.InstanceId}: due {item.ScheduledFireTimeUtc:O}, fired {item.FireTimeUtc:O}")));

        Assert.Equal(TriggerCount, executions.Count);
        Assert.Equal(
            [.. Enumerable.Range(0, TriggerCount).Select(static index => $"roles-{index}")],
            executions.Select(static item => item.TriggerName).Order(StringComparer.Ordinal).ToArray());
        Assert.All(executions, static item => Assert.Equal("worker-roles", item.InstanceId));
        Assert.Equal(SchedulerStatus.Created, web.Status);
        Assert.Equal(0, await OperationsSpikeDatabase.CountTriggersAsync(
            fixture.TargetAdminConnectionString, "roles-%", cancellationToken));

        await worker.Shutdown(true, cancellationToken);
    }
}
