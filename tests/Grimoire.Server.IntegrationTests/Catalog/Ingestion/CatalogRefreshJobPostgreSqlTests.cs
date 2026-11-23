using System.Data;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Operations;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// <c>catalog.refresh</c> on a real worker (task 4.2): a seed refresh runs the bootstrap
/// rules and completes its job in the import transaction; malformed arguments cancel it.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogRefreshJobPostgreSqlTests(PostgreSqlFixture fixture, ITestOutputHelper output)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void TheKindAndWeeklyScheduleAreRegistered()
    {
        var services = new ServiceCollection().AddCatalogIngestion();

        Assert.Contains(services, descriptor =>
            descriptor.ImplementationInstance is JobKindRegistration registration &&
            registration.Kind == CatalogJobKinds.Refresh &&
            registration.HandlerType == typeof(CatalogRefreshJobHandler));
        Assert.Contains(services, descriptor =>
            descriptor.ImplementationInstance is JobSchedule { Name: CatalogJobKinds.WeeklySnapshotScheduleName, Kind: CatalogJobKinds.RefreshKind });
    }

    [Theory]
    [InlineData("bogus", null, null, "Invalid catalog refresh job args: source_kind is invalid")]
    [InlineData("seed", "cards.json", null, "Invalid catalog refresh job args: from_file is not supported for seed imports")]
    [InlineData("seed", null, "sets.json", "Invalid catalog refresh job args: sets_from_file is not supported for seed imports")]
    public void MalformedArgumentsAreInvalid(string sourceKind, string? fromFile, string? setsFromFile, string message)
    {
        var exception = Assert.Throws<InvalidJobArgumentsException>(() =>
            CatalogRefreshJobHandler.ToRequest(new CatalogRefreshJobArgs(sourceKind, false, fromFile, setsFromFile)));
        Assert.Equal(message, exception.Message);
    }

    [Fact]
    public async Task ASeedRefreshJobImportsAndCompletesInTheImportTransactionAndASecondIsANoOp()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        using var scratch = new ScratchDirectory();
        CatalogImportDatabase.WriteSeedBundle(scratch.Combine("seed"), JsonArray([Card("c3000000-0000-4000-8000-000000000001", "b3000000-0000-4000-8000-000000000001")]), JsonArray([Set("ldg")]));
        Configure(harness, scratch);
        var worker = await harness.StartWorkerAsync("catalog-worker", Cancellation);

        var first = await EnqueueAsync(worker, new CatalogRefreshJobArgs("seed"));
        var row = await harness.WaitForJobAsync(first, job => job.State is JobStates.Completed or JobStates.Cancelled or JobStates.Discarded, Cancellation);

        Assert.Equal(JobStates.Completed, row.State);
        Assert.Equal(1, row.Attempt);
        Assert.Equal(1L, await ScalarAsync<long>($"SELECT count(*) FROM public.catalog_imports WHERE status = 'completed' AND source_kind = 'seed' AND target_job_id = {first}"));
        // One transaction wrote the completed audit and the completed job.
        Assert.True(await ScalarAsync<bool>(
            $"SELECT (SELECT xmin::text FROM public.catalog_imports WHERE target_job_id = {first}) = (SELECT xmin::text FROM grimoire_operations.jobs WHERE id = {first})"));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM public.catalog_prints"));

        var second = await EnqueueAsync(worker, new CatalogRefreshJobArgs("seed"));
        var noOp = await harness.WaitForJobAsync(second, job => job.State is JobStates.Completed or JobStates.Cancelled or JobStates.Discarded, Cancellation);

        Assert.Equal(JobStates.Completed, noOp.State);
        Assert.Equal(0L, await ScalarAsync<long>($"SELECT count(*) FROM public.catalog_imports WHERE target_job_id = {second}"));
    }

    /// <summary>
    /// Log a local file import: a snapshot job over a card file in a subdirectory of the
    /// import directory writes one completion event with the audit id, job id, counts, and
    /// elapsed time, naming the file by its base name only; no event carries the directory
    /// or the file's contents.
    /// </summary>
    [Fact]
    public async Task ALocalFileImportJobLogsOneCompletionEventWithTheBaseNameOnly()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        using var scratch = new ScratchDirectory();
        CatalogImportDatabase.WriteSeedBundle(scratch.Combine("seed"), JsonArray([]), JsonArray([Set("ldg")]));
        Configure(harness, scratch);
        const string Subdirectory = "operator-drop-zone";
        const string CardName = "Sentinel Card Contents";
        var file = scratch.Write(
            Path.Combine("imports", Subdirectory, "local-cards.json"),
            JsonArray([
                Card("c3000000-0000-4000-8000-000000000011", "b3000000-0000-4000-8000-000000000011", CardName),
                Card("c3000000-0000-4000-8000-000000000012", "b3000000-0000-4000-8000-000000000011", CardName, collectorNumber: "2"),
                Card("c3000000-0000-4000-8000-000000000013", "b3000000-0000-4000-8000-000000000013", extra: new Dictionary<string, JsonNode?> { ["name"] = null })
            ]));
        var worker = await harness.StartWorkerAsync("catalog-worker", Cancellation);

        var job = await EnqueueAsync(worker, new CatalogRefreshJobArgs("snapshot", FromFile: file));
        var row = await harness.WaitForJobAsync(job, job => job.State is JobStates.Completed or JobStates.Cancelled or JobStates.Discarded, Cancellation);

        Assert.Equal(JobStates.Completed, row.State);
        var importId = await ScalarAsync<Guid>($"SELECT id FROM public.catalog_imports WHERE status = 'completed' AND source_kind = 'snapshot' AND target_job_id = {job}");
        var completed = Assert.Single(harness.Logs.Entries, static entry => entry.EventId.Id == 1560);
        Assert.Equal(
            ("CatalogImportCompleted", CatalogImportService.JobRoute, importId, (long?)job, 2, 1, 1, 1, "local-cards.json"),
            (completed.EventId.Name,
                completed.Properties["route"] as string,
                (Guid)completed.Properties["importId"]!,
                completed.Properties["jobId"] as long?,
                (int)completed.Properties["prints"]!,
                (int)completed.Properties["oracles"]!,
                (int)completed.Properties["sets"]!,
                (int)completed.Properties["skipped"]!,
                completed.Properties["fileName"] as string));
        Assert.InRange((double)completed.Properties["elapsedMs"]!, 0, double.MaxValue);
        Assert.Contains("file=local-cards.json ", completed.Message, StringComparison.Ordinal);

        var directory = Path.GetDirectoryName(file)!;
        string[] forbidden = [directory, scratch.Root, Subdirectory, CardName, "c3000000-0000-4000-8000-000000000011"];
        Assert.All(harness.Logs.Entries, entry => Assert.All(forbidden, text => Assert.DoesNotContain(text, entry.SearchableText, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task MalformedOrUnconfinedArgumentsCancelTheJobWithoutAnAudit()
    {
        await using var harness = await OperationsHarness.CreateAsync(fixture, output, Cancellation, realTime: true);
        using var scratch = new ScratchDirectory();
        CatalogImportDatabase.WriteSeedBundle(scratch.Combine("seed"), JsonArray([]), JsonArray([Set("ldg")]));
        Configure(harness, scratch);
        var worker = await harness.StartWorkerAsync("catalog-worker", Cancellation);

        var bogus = await EnqueueAsync(worker, new CatalogRefreshJobArgs("bogus"));
        var outside = await EnqueueAsync(worker, new CatalogRefreshJobArgs("snapshot", FromFile: "/etc/hosts"));

        var bogusRow = await harness.WaitForJobAsync(bogus, job => job.State == JobStates.Cancelled, Cancellation);
        var outsideRow = await harness.WaitForJobAsync(outside, job => job.State == JobStates.Cancelled, Cancellation);

        Assert.Contains(bogusRow.Errors, error => error.Contains("Invalid catalog refresh job args: source_kind is invalid", StringComparison.Ordinal));
        Assert.Contains(outsideRow.Errors, error => error.Contains("Invalid catalog refresh job args: from_file", StringComparison.Ordinal));
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM public.catalog_imports"));
    }

    private static void Configure(OperationsHarness harness, ScratchDirectory scratch)
    {
        Directory.CreateDirectory(scratch.Combine("imports"));
        harness.ConfigureNodes = services =>
        {
            CatalogImportDatabase.AddCatalogSeams(services, new StubScryfallHandler());
            services.Configure<CatalogIngestionOptions>(options =>
            {
                options.SeedDirectory = scratch.Combine("seed");
                options.ImportDirectory = scratch.Combine("imports");
                options.CacheDirectory = scratch.Combine("cache");
            });
        };
    }

    private async Task<long> EnqueueAsync(OperationsNode node, CatalogRefreshJobArgs args)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
        using var result = await node.Enqueuer.EnqueueAsync(
            transaction,
            new JobRequest<CatalogRefreshJobArgs>(CatalogJobKinds.RefreshKind, args, CatalogJobKinds.RefreshUniqueKey(args)),
            Cancellation);
        await transaction.CommitAsync(Cancellation);
        return result.Job.Id;
    }

    private async Task<T> ScalarAsync<T>(string sql)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync(Cancellation))!;
    }
}
