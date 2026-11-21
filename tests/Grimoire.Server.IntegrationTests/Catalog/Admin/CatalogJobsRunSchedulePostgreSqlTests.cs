using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Catalog.Admin;

/// <summary>
/// delivery-and-operability "Fire a registered schedule on demand": <c>jobs run-schedule</c>
/// in the <c>jobs</c> mode, with its scheduler unstarted, stores a one-off fire that a started
/// worker runs through the schedule enqueue job, so the job is queued through the cron fire's
/// partition rules; a second run while that job is incomplete reuses it; the cron trigger's
/// next fire time does not move; an unknown name exits <c>2</c> with nothing queued; a fire no
/// worker runs in time is withdrawn; and a fire whose enqueue fails exits <c>1</c>.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogJobsRunSchedulePostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private const string DailySignal = CatalogJobKinds.DailySignalScheduleName;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task RunScheduleQueuesThenReusesTheSignalJobWithoutMovingItsCron()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        var scryfall = new BlockingScryfallSource();
        harness.ConfigureNodes = services => services.AddSingleton<IScryfallSource>(scryfall);

        // A completed snapshot is the signal's baseline, so the job reaches the blocked source.
        await fixture.ExecuteTargetMigratorAsync(
            RecurringWorkSeed.Import(Guid.NewGuid(), finishedAt: DateTimeOffset.UtcNow.AddDays(-1)),
            Cancellation);
        await harness.StartWorkerAsync("worker-a", Cancellation);

        await using var jobs = await StartJobsModeAsync();
        var quartz = await jobs.Services.GetRequiredService<OperationsScheduler>().GetAsync(Cancellation);
        Assert.False(jobs.Services.GetRequiredService<OperationsScheduler>().IsStarted);
        var cron = await quartz.GetTrigger(OperationsJobKeys.Schedule(DailySignal), Cancellation);
        Assert.NotNull(cron);
        var nextFire = cron.NextFireTimeUtc;

        var (code, text, error) = await jobs.RunAsync("run-schedule", DailySignal);

        Assert.True(code == 0, error);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var signals = await SignalJobIdsAsync();
        var id = Assert.Single(signals);
        Assert.StartsWith($"Schedule {DailySignal} queued {CatalogJobKinds.SignalKind} job #{id} in {CatalogJobKinds.SignalQueue} (state: ", lines[0], StringComparison.Ordinal);
        using (var summary = JsonDocument.Parse(lines[1]))
        {
            Assert.Equal(id, summary.RootElement.GetProperty("id").GetInt64());
            Assert.Equal(CatalogJobKinds.SignalUniqueKey, summary.RootElement.GetProperty("uniqueKey").GetString());
        }

        // The signal job now holds its partition: it is executing inside the blocked source.
        await scryfall.Entered.Task.WaitAsync(OperationsHarness.RealTimeLimit, Cancellation);
        (code, text, error) = await jobs.RunAsync("run-schedule", DailySignal);

        Assert.True(code == 0, error);
        Assert.StartsWith($"Schedule {DailySignal} reused {CatalogJobKinds.SignalKind} job #{id} in {CatalogJobKinds.SignalQueue} (state: executing).", text, StringComparison.Ordinal);
        Assert.Equal([id], await SignalJobIdsAsync());

        var after = await quartz.GetTrigger(OperationsJobKeys.Schedule(DailySignal), Cancellation);
        Assert.Equal(nextFire, after!.NextFireTimeUtc);
        await AssertNoManualFireAsync(quartz);

        scryfall.Release.TrySetResult();
    }

    [Fact]
    public async Task AnUnknownScheduleExitsTwoAndQueuesNothing()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        harness.ConfigureNodes = services => services.AddSingleton<IScryfallSource>(new BlockingScryfallSource());
        await harness.StartWorkerAsync("worker-a", Cancellation);
        await using var jobs = await StartJobsModeAsync();

        var (code, text, error) = await jobs.RunAsync("run-schedule", "no-such-schedule");

        Assert.Equal((2, string.Empty), (code, text));
        Assert.Equal("Schedule no-such-schedule is not registered; nothing was queued.", error.TrimEnd());
        var quartz = await jobs.Services.GetRequiredService<OperationsScheduler>().GetAsync(Cancellation);
        await AssertNoManualFireAsync(quartz);
        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM grimoire_operations.jobs WHERE kind LIKE 'catalog.%'", Cancellation));
    }

    [Fact]
    public async Task AFireNoWorkerRunsIsWithdrawnAndQueuesNothing()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        harness.ConfigureNodes = services => services.AddSingleton<IScryfallSource>(new BlockingScryfallSource());

        // The worker registers the schedule triggers, then stops, so nothing runs the fire.
        var worker = await harness.StartWorkerAsync("worker-a", Cancellation);
        await worker.StopAsync();
        await using var jobs = await StartJobsModeAsync();

        var run = await jobs.Services.GetRequiredService<IJobScheduleRunner>()
            .RunAsync(DailySignal, TimeSpan.FromSeconds(2), Cancellation);

        Assert.Equal(new JobScheduleRun(JobScheduleRunOutcome.NoWorker, null), run);
        var quartz = await jobs.Services.GetRequiredService<OperationsScheduler>().GetAsync(Cancellation);
        await AssertNoManualFireAsync(quartz);
        Assert.Empty(await SignalJobIdsAsync());
    }

    [Fact]
    public async Task AFireWhoseEnqueueFailsExitsOneAndNamesNoJob()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        harness.ConfigureNodes = services => services.AddSingleton<IScryfallSource>(new BlockingScryfallSource());

        // A database fault the enqueue cannot get past: every signal job insert is refused.
        await fixture.ExecuteTargetAdminAsync(
            $"""
            CREATE FUNCTION grimoire_operations.test_refuse_signal() RETURNS trigger LANGUAGE plpgsql AS
            $$ BEGIN RAISE EXCEPTION 'refused by test'; END $$;
            CREATE TRIGGER test_refuse_signal BEFORE INSERT ON grimoire_operations.jobs
            FOR EACH ROW WHEN (NEW.kind = '{CatalogJobKinds.SignalKind}') EXECUTE FUNCTION grimoire_operations.test_refuse_signal();
            """,
            Cancellation);
        await harness.StartWorkerAsync("worker-a", Cancellation);
        await using var jobs = await StartJobsModeAsync();

        var (code, text, error) = await jobs.RunAsync("run-schedule", DailySignal);

        Assert.Equal((1, string.Empty), (code, text));
        Assert.Equal($"Schedule {DailySignal} fired, but its enqueue queued no job; see the worker log.", error.TrimEnd());
        Assert.Empty(await SignalJobIdsAsync());
        var quartz = await jobs.Services.GetRequiredService<OperationsScheduler>().GetAsync(Cancellation);
        await AssertNoManualFireAsync(quartz);
    }

    /// <summary>Only the cron schedule triggers remain on the enqueue job: no manual fire is left behind.</summary>
    private static async Task AssertNoManualFireAsync(IScheduler quartz)
    {
        var triggers = await quartz.GetTriggersOfJob(OperationsJobKeys.EnqueueJob, Cancellation);
        Assert.NotEmpty(triggers);
        Assert.All(triggers, static trigger => Assert.Equal(OperationsJobKeys.ScheduleTriggerGroup, trigger.Key.Group));
    }

    private Task<List<long>> SignalJobIdsAsync() =>
        fixture.ScalarTargetAdminAsync<string>(
                $"SELECT coalesce(string_agg(id::text, ',' ORDER BY id), '') FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.SignalKind}'",
                Cancellation)
            .ContinueWith(
                static task => task.Result.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToList(),
                TaskScheduler.Default);

    private async Task<JobsMode> StartJobsModeAsync()
    {
        var logs = new TestLogCollectorProvider();
        var services = TargetServices.Create(TargetRuntimeMode.Jobs, fixture.TargetSettings(), logs);
        var mode = new JobsMode(services, logs);
        try
        {
            await services.GetRequiredService<TargetOneShotGuard>().RunAsync(Cancellation);
            return mode;
        }
        catch
        {
            await mode.DisposeAsync();
            throw;
        }
    }

    private sealed class JobsMode(ServiceProvider services, TestLogCollectorProvider logs) : IAsyncDisposable
    {
        public ServiceProvider Services => services;

        public async Task<(int Code, string Output, string Error)> RunAsync(params string[] arguments)
        {
            Assert.True(CatalogJobsArguments.TryParse(arguments, out var parsed, out var parseError), parseError);
            await using var output = new StringWriter();
            await using var error = new StringWriter();
            var code = await services.GetRequiredService<ICatalogJobsCommand>().RunAsync(parsed, output, error, Cancellation);
            return (code, output.ToString(), error.ToString());
        }

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            logs.Dispose();
        }
    }

    /// <summary>A Scryfall source whose first call blocks until released, so the signal job stays executing.</summary>
    private sealed class BlockingScryfallSource : IScryfallSource
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<ScryfallBulkDataset> FetchBulkDatasetAsync(string datasetType, CancellationToken cancellationToken)
        {
            await BlockAsync(cancellationToken);
            throw new ScryfallSourceException("released");
        }

        public async Task<ScryfallFetchedDocument> FetchSetsAsync(CancellationToken cancellationToken)
        {
            await BlockAsync(cancellationToken);
            throw new ScryfallSourceException("released");
        }

        public Task<ScryfallFetchedDocument> FetchSymbologyAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ScryfallCachedBulkFile> EnsureBulkFileAsync(ScryfallBulkDataset dataset, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private async Task BlockAsync(CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }
}
