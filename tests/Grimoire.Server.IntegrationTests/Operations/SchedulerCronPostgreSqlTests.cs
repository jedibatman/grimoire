using Grimoire.Server.IntegrationTests.Persistence;
using Grimoire.Server.OperationsSpikeHost;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The spike's Cron check (design Decision 2): a UTC cron trigger with the
/// <c>DoNothing</c> misfire instruction, with every scheduler down across missed
/// occurrences, fires none of them and fires the next occurrence on time. Real time
/// with short intervals stands in for the daily schedules: a five-second cron and a
/// one-second misfire threshold in place of 60 seconds.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class SchedulerCronPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private const string TriggerName = "cron-every-five-seconds";
    private static readonly TimeSpan Period = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task UtcCronWithDoNothingSkipsOccurrencesMissedWhileDownAndFiresTheNextOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await OperationsSpikeDatabase.ResetAndMigrateAsync(fixture, cancellationToken);
        var probe = new SpikeProbe();

        DateTimeOffset downAt;
        await using (var firstFactory = BuildNode("cron-node-1", probe))
        {
            var first = await firstFactory.GetScheduler(cancellationToken);
            await first.Start(cancellationToken);
            var job = OperationsSpikeDatabase.CountingJob("cron");
            await first.ScheduleJob(
                job,
                TriggerBuilder.Create()
                    .WithIdentity(TriggerName, OperationsSpikeDatabase.SpikeGroup)
                    .ForJob(job)
                    .WithSchedule(CronScheduleBuilder.Create("0/5 * * * * ?")
                        .InTimeZone(TimeZoneInfo.Utc)
                        .WithMisfireInstruction(CronTriggerMisfireInstruction.DoNothing))
                    .Build(),
                cancellationToken: cancellationToken);

            await probe.WaitForAsync(static items => items.Count >= 1, TimeSpan.FromSeconds(10), cancellationToken);
            await first.Shutdown(true, cancellationToken);
            downAt = DateTimeOffset.UtcNow;
        }

        Assert.Equal("UTC", await OperationsSpikeDatabase.ScalarAsync<string>(
            fixture.TargetAdminConnectionString,
            $"SELECT time_zone_id FROM grimoire_operations.qrtz_cron_triggers WHERE trigger_name = '{TriggerName}'",
            cancellationToken));
        var firesBeforeDown = probe.Events.Count;

        // Down across at least two occurrences; the stored next fire time is one of them.
        await Task.Delay(Period * 2 + TimeSpan.FromSeconds(1.5), cancellationToken);
        var restartAt = DateTimeOffset.UtcNow;
        // Quartz.NET stores times as UTC ticks.
        var storedNextFire = new DateTimeOffset(
            await OperationsSpikeDatabase.ScalarAsync<long>(
                fixture.TargetAdminConnectionString,
                $"SELECT next_fire_time FROM grimoire_operations.qrtz_triggers WHERE trigger_name = '{TriggerName}'",
                cancellationToken),
            TimeSpan.Zero);
        output.WriteLine($"down {downAt:O}, restart {restartAt:O}, stored next fire {storedNextFire:O}");
        Assert.InRange(storedNextFire, downAt - Period, restartAt - Period);

        await using var secondFactory = BuildNode("cron-node-2", probe);
        var second = await secondFactory.GetScheduler(cancellationToken);
        await second.Start(cancellationToken);
        await probe.WaitForAsync(
            static items => items.Any(static item => item.InstanceId == "cron-node-2"),
            TimeSpan.FromSeconds(15),
            cancellationToken);
        await second.Shutdown(true, cancellationToken);

        var events = probe.Events;
        output.WriteLine(string.Join(Environment.NewLine, events.Select(static item =>
            $"{item.InstanceId}: due {item.ScheduledFireTimeUtc:O}, fired {item.FireTimeUtc:O}")));

        // Nothing fired for an occurrence due while every scheduler was down.
        Assert.DoesNotContain(events, item =>
            item.ScheduledFireTimeUtc > downAt && item.ScheduledFireTimeUtc < restartAt);
        Assert.Equal(firesBeforeDown, events.Count(static item => item.InstanceId == "cron-node-1"));

        // The first fire after the restart is a real occurrence after the restart, on time.
        var next = events.Where(static item => item.InstanceId == "cron-node-2").MinBy(static item => item.FireTimeUtc)!;
        Assert.NotNull(next.ScheduledFireTimeUtc);
        var due = next.ScheduledFireTimeUtc.Value;
        Assert.True(due >= restartAt, $"The first fire after the restart was due {due:O}, before the restart.");
        Assert.True(due <= restartAt + Period * 2, $"The first fire after the restart was due {due:O}.");
        Assert.Equal(0, due.ToUnixTimeMilliseconds() % (long)Period.TotalMilliseconds);
        // Quartz may fire a few milliseconds before the due instant (its acquisition
        // window), so allow a small negative tolerance.
        Assert.InRange(next.FireTimeUtc - due, TimeSpan.FromMilliseconds(-50), TimeSpan.FromSeconds(1.5));
    }

    private StandaloneSchedulerFactory BuildNode(string instanceId, SpikeProbe probe)
    {
        return SpikeSchedulers.Build(
            fixture.TargetWebConnectionString,
            instanceId,
            probe,
            store: static options => options.MisfireThreshold = TimeSpan.FromSeconds(1));
    }
}
