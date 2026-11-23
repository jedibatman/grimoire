using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Retention;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Catalog.Operations;
using Grimoire.Server.IntegrationTests.Catalog.Summaries;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.OpenApi;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Catalog.Admin;

/// <summary>
/// The <c>catalog-sync</c> and <c>jobs</c> one-shot modes (design Decision 12) through the
/// production registrations for each mode on a migrated, marked database, after the
/// target-database guard opens the write gate: Phoenix's output lines, the snake_case summary,
/// the exit codes, and the <c>cli</c> actor and transport.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogAdminCommandPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task CatalogSyncQueuesOneSnapshotRefreshAndReportsReuse()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.CatalogSync);

        var (code, output, error) = await host.SyncAsync([]);

        Assert.Equal((0, string.Empty), (code, error));
        var lines = Lines(output);
        Assert.Equal(2, lines.Length);
        var id = await fixture.ScalarTargetAdminAsync<long>(
            $"SELECT max(id) FROM grimoire_operations.jobs WHERE kind = '{CatalogJobKinds.RefreshKind}'",
            Cancellation);
        Assert.Equal($"Queued catalog refresh job #{id} in catalog_refresh (state: Queued, source: snapshot).", lines[0]);
        using (var summary = JsonDocument.Parse($$"""{"data":{{lines[1]}}}"""))
        {
            PublicOpenApiDocument.AssertConformsDeeply(
                "/api/v1/admin/catalog/mtg/import", 202, "application/json", summary.RootElement, "post");
            Assert.Equal(id, summary.RootElement.GetProperty("data").GetProperty("id").GetInt64());
        }

        var enqueued = Assert.Single(host.Logs.Entries, static entry => entry.EventId.Id == 1520);
        Assert.Contains("transport=cli", enqueued.Message, StringComparison.Ordinal);

        (code, output, error) = await host.SyncAsync(new CatalogSyncArguments(true, null, null));

        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal($"Catalog refresh job #{id} is already queued in catalog_refresh (state: Queued).", Lines(output)[0]);
        Assert.Equal(1L, await CatalogAdminTestSupport.RefreshJobCountAsync(fixture, Cancellation));
        Assert.Equal("""{"force": false, "source_kind": "snapshot"}""", await CatalogAdminTestSupport.ArgsAsync(fixture, id, Cancellation));
    }

    /// <summary>
    /// The command's values reach validation raw, as Phoenix's <c>OptionParser</c> passes them:
    /// a blank or relative path fails under its field and exits <c>2</c>; a confined file is
    /// stored canonical. Neither the output nor a log carries the directory.
    /// </summary>
    [Fact]
    public async Task CatalogSyncValidatesItsFilesLikeTheOtherSeams()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.CatalogSync);

        var (code, output, error) = await host.SyncAsync(new CatalogSyncArguments(false, "", "relative.json"));

        Assert.Equal((2, string.Empty), (code, output));
        Assert.Equal(
            "MTG catalog refresh enqueue failed: from_file can't be blank, sets_from_file must be an absolute path",
            error.TrimEnd());
        Assert.Equal(0L, await CatalogAdminTestSupport.RefreshJobCountAsync(fixture, Cancellation));

        var cards = Path.Combine(host.Directory, "cards.json");
        await File.WriteAllTextAsync(cards, "[]", Cancellation);
        (code, _, error) = await host.SyncAsync(new CatalogSyncArguments(false, cards, null));

        Assert.Equal((0, string.Empty), (code, error));
        var id = await fixture.ScalarTargetAdminAsync<long>("SELECT max(id) FROM grimoire_operations.jobs", Cancellation);
        using var args = JsonDocument.Parse(await CatalogAdminTestSupport.ArgsAsync(fixture, id, Cancellation));
        Assert.EndsWith("/cards.json", args.RootElement.GetProperty("from_file").GetString(), StringComparison.Ordinal);
        Assert.All(host.Logs.Entries, entry => Assert.DoesNotContain(host.Directory, entry.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// "An operator passes an unconfined file to catalog-sync": an absolute path outside
    /// <c>Catalog:ImportDirectory</c> fails under <c>from_file</c>, exits <c>2</c>, and enqueues
    /// nothing. Neither the output nor a log names the outside directory.
    /// </summary>
    [Fact]
    public async Task CatalogSyncRefusesAFileOutsideTheImportDirectory()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.CatalogSync);
        var outside = System.IO.Directory.CreateTempSubdirectory("grimoire-outside-").FullName;
        try
        {
            var cards = Path.Combine(outside, "cards.json");
            await File.WriteAllTextAsync(cards, "[]", Cancellation);
            Assert.True(Path.IsPathRooted(cards));

            var (code, output, error) = await host.SyncAsync(new CatalogSyncArguments(false, cards, null));

            Assert.Equal((2, string.Empty), (code, output));
            Assert.Equal("MTG catalog refresh enqueue failed: from_file must be inside the import directory", error.TrimEnd());
            Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>("SELECT count(*) FROM grimoire_operations.jobs", Cancellation));
            Assert.DoesNotContain(outside, error, StringComparison.Ordinal);
            Assert.All(host.Logs.Entries, entry => Assert.DoesNotContain(outside, entry.Message, StringComparison.Ordinal));
        }
        finally
        {
            System.IO.Directory.Delete(outside, recursive: true);
        }
    }

    /// <summary>
    /// analytics-and-operations "Pricing triggers are enumerated", for the operator commands:
    /// with a ready catalog, <c>catalog-sync</c> (plain, forced, and from a file), <c>jobs list</c>,
    /// <c>jobs retry</c>, and <c>jobs cancel</c> never create a <c>catalog.pricing_refresh</c> job.
    /// <c>jobs run-schedule daily-pricing</c> is the daily schedule's own fire, which the
    /// scenario allows.
    /// </summary>
    [Fact]
    public async Task NoSyncOrJobsRecoveryCommandEnqueuesPricing()
    {
        await using (var sync = await CommandHost.StartAsync(fixture, TargetRuntimeMode.CatalogSync))
        {
            await SeedReadyCatalogAsync();
            var cards = Path.Combine(sync.Directory, "cards.json");
            await File.WriteAllTextAsync(cards, "[]", Cancellation);

            Assert.Equal(0, (await sync.SyncAsync([])).Code);
            Assert.Equal(0, (await sync.SyncAsync(new CatalogSyncArguments(true, null, null))).Code);
            await fixture.ExecuteTargetAdminAsync(
                "UPDATE grimoire_operations.jobs SET state = 'cancelled', cancelled_at = now()", Cancellation);
            Assert.Equal(0, (await sync.SyncAsync(new CatalogSyncArguments(true, cards, null))).Code);

            Assert.Equal(2L, await CatalogAdminTestSupport.RefreshJobCountAsync(fixture, Cancellation));
            Assert.Equal(0L, await CatalogAdminTestSupport.PricingJobCountAsync(fixture, Cancellation));
        }

        await using var jobs = await CommandHost.StartAsync(fixture, TargetRuntimeMode.Jobs);
        await SeedReadyCatalogAsync();
        var discarded = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.RefreshKind, "discarded", Cancellation);
        var queued = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.RefreshKind, "available", Cancellation);

        Assert.Equal(0, (await jobs.JobsAsync("list")).Code);
        Assert.Equal(0, (await jobs.JobsAsync("list", "--queue", CatalogJobKinds.PricingRefreshQueue)).Code);
        Assert.Equal(0, (await jobs.JobsAsync("retry", $"{discarded}")).Code);
        Assert.Equal(0, (await jobs.JobsAsync("cancel", $"{queued}")).Code);
        Assert.Equal(2, (await jobs.JobsAsync("retry", "999999")).Code);
        Assert.Equal(2, (await jobs.JobsAsync("cancel", "999999")).Code);

        Assert.Equal(0L, await CatalogAdminTestSupport.PricingJobCountAsync(fixture, Cancellation));
        Assert.Equal(2L, await fixture.ScalarTargetAdminAsync<long>("SELECT count(*) FROM grimoire_operations.jobs", Cancellation));
    }

    [Fact]
    public async Task CommandsRefuseToRunBeforeTheGuardOpensTheGate()
    {
        await using var sync = await CommandHost.StartAsync(fixture, TargetRuntimeMode.CatalogSync, runGuard: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sync.SyncAsync([]));

        await using var jobs = await CommandHost.StartAsync(fixture, TargetRuntimeMode.Jobs, runGuard: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => jobs.JobsAsync("list"));
        Assert.Equal(0L, await CatalogAdminTestSupport.RefreshJobCountAsync(fixture, Cancellation));
    }

    [Fact]
    public async Task JobsListsRecentJobsWithFilters()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.Jobs);

        var (code, output, _) = await host.JobsAsync("list");
        Assert.Equal((0, "No jobs found."), (code, output.TrimEnd()));

        var refresh = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.RefreshKind, "available", Cancellation);
        var pricing = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.PricingRefreshKind, "discarded", Cancellation);

        (code, output, _) = await host.JobsAsync("list");
        var lines = Lines(output);
        Assert.Equal(0, code);
        Assert.Equal("ID\tKIND\tQUEUE\tSTATE\tATTEMPT\tINSERTED AT", lines[0]);
        Assert.Equal(3, lines.Length);
        Assert.All(lines[1..], static line => Assert.Equal(6, line.Split('\t').Length));
        Assert.Contains(lines, line => line.StartsWith($"{refresh}\tcatalog.refresh\tcatalog_refresh\tavailable\t0/1\t", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith($"{pricing}\tcatalog.pricing_refresh\tpricing_refresh\tdiscarded\t1/1\t", StringComparison.Ordinal));
        Assert.All(lines[1..], static line => Assert.Matches(@"\t\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", line));

        (_, output, _) = await host.JobsAsync("list", "--state", "discarded");
        Assert.Equal([pricing.ToString(System.Globalization.CultureInfo.InvariantCulture)], Lines(output)[1..].Select(static line => line.Split('\t')[0]));

        (_, output, _) = await host.JobsAsync("list", "--queue=catalog_refresh");
        Assert.Equal([refresh.ToString(System.Globalization.CultureInfo.InvariantCulture)], Lines(output)[1..].Select(static line => line.Split('\t')[0]));
    }

    [Fact]
    public async Task JobsRetriesAndCancelsRefreshJobsAsTheCliActor()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.Jobs);
        var queued = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.RefreshKind, "available", Cancellation);
        var discarded = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.PricingRefreshKind, "discarded", Cancellation);
        var signal = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.SignalKind, "discarded", Cancellation);
        var running = await CatalogAdminTestSupport.InsertJobAsync(fixture, CatalogJobKinds.RefreshKind, "executing", Cancellation);

        var (code, output, error) = await host.JobsAsync("cancel", $"{queued}");
        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal($"Cancelled snapshot refresh job #{queued} in catalog_refresh (state: Cancelled).", output.TrimEnd());

        (code, output, error) = await host.JobsAsync("cancel", $"{queued}");
        Assert.Equal((2, string.Empty), (code, output));
        Assert.Equal($"Job #{queued} cannot be cancelled in its current state (state: Cancelled).", error.TrimEnd());

        (code, output, error) = await host.JobsAsync("retry", $"{queued}");
        Assert.Equal((2, string.Empty), (code, output));
        Assert.Equal($"Job #{queued} cannot be retried in its current state (state: Cancelled).", error.TrimEnd());

        // "An operator cancels a running job from the command line": refused, nothing changes.
        (code, output, error) = await host.JobsAsync("cancel", $"{running}");
        Assert.Equal((2, string.Empty), (code, output));
        Assert.Equal($"Job #{running} cannot be cancelled in its current state (state: Running).", error.TrimEnd());
        Assert.Equal("executing", await fixture.ScalarTargetAdminAsync<string>(
            $"SELECT state FROM grimoire_operations.jobs WHERE id = {running}", Cancellation));

        (code, output, error) = await host.JobsAsync("retry", $"{discarded}");
        Assert.Equal((0, string.Empty), (code, error));
        Assert.Equal($"Retried pricing refresh job #{discarded} in pricing_refresh (state: Queued).", output.TrimEnd());

        foreach (var action in new[] { "retry", "cancel" })
        {
            foreach (var missing in new[] { signal, 999999L })
            {
                (code, output, error) = await host.JobsAsync(action, $"{missing}");
                Assert.Equal((2, string.Empty), (code, output));
                Assert.Equal($"Job #{missing} was not found among catalog and pricing refresh jobs.", error.TrimEnd());
            }
        }

        Assert.Equal("discarded", await fixture.ScalarTargetAdminAsync<string>(
            $"SELECT state FROM grimoire_operations.jobs WHERE id = {signal}", Cancellation));
        var actions = host.Logs.Entries.Where(static entry => entry.EventId.Id == 1610).ToList();
        Assert.Equal(9, actions.Count);
        Assert.All(actions, static entry => Assert.Contains("actor=cli", entry.Message, StringComparison.Ordinal));
    }

    /// <summary>
    /// "An operator retries a non-catalog job from the command line": <c>jobs retry</c> and
    /// <c>jobs cancel</c> report an <c>operations.prune</c> job as not found and exit <c>2</c>,
    /// the row is unchanged, and <c>jobs list</c> still shows it.
    /// </summary>
    [Fact]
    public async Task JobsRecoveryTreatsAPruneJobAsMissingButListsIt()
    {
        await using var host = await CommandHost.StartAsync(fixture, TargetRuntimeMode.Jobs);
        var discarded = await CatalogAdminTestSupport.InsertJobAsync(fixture, JobPruneHandler.Kind, "discarded", Cancellation);
        var available = await CatalogAdminTestSupport.InsertJobAsync(fixture, JobPruneHandler.Kind, "available", Cancellation);
        var before = (
            await CatalogAdminTestSupport.RowAsync(fixture, discarded, Cancellation),
            await CatalogAdminTestSupport.RowAsync(fixture, available, Cancellation));

        foreach (var (action, id) in new[] { ("retry", discarded), ("cancel", available), ("retry", available), ("cancel", discarded) })
        {
            var (code, output, error) = await host.JobsAsync(action, $"{id}");
            Assert.Equal((2, string.Empty), (code, output));
            Assert.Equal($"Job #{id} was not found among catalog and pricing refresh jobs.", error.TrimEnd());
        }

        Assert.Equal(
            before,
            (await CatalogAdminTestSupport.RowAsync(fixture, discarded, Cancellation),
                await CatalogAdminTestSupport.RowAsync(fixture, available, Cancellation)));

        var (listed, text, _) = await host.JobsAsync("list");
        Assert.Equal(0, listed);
        var lines = Lines(text);
        Assert.Contains(lines, line => line.StartsWith($"{discarded}\t{JobPruneHandler.Kind}\t{JobPruneHandler.Queue}\tdiscarded\t", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith($"{available}\t{JobPruneHandler.Kind}\t{JobPruneHandler.Queue}\tavailable\t", StringComparison.Ordinal));
    }

    private Task SeedReadyCatalogAsync() =>
        fixture.ExecuteTargetMigratorAsync(
            RecurringWorkSeed.Import(Guid.NewGuid(), finishedAt: DateTimeOffset.UtcNow.AddDays(-1)),
            Cancellation);

    private static string[] Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(static line => line.TrimEnd('\r')).ToArray();

    /// <summary>One mode's production registrations over a reset, migrated database and a temporary import directory.</summary>
    private sealed class CommandHost : IAsyncDisposable
    {
        private CommandHost(ServiceProvider services, string directory, TestLogCollectorProvider logs)
        {
            Services = services;
            Directory = directory;
            Logs = logs;
        }

        public ServiceProvider Services { get; }

        public string Directory { get; }

        public TestLogCollectorProvider Logs { get; }

        public static async Task<CommandHost> StartAsync(PostgreSqlFixture fixture, TargetRuntimeMode mode, bool runGuard = true)
        {
            await fixture.ResetAsync(Cancellation);
            await fixture.MigrateAsync(Cancellation);
            var directory = System.IO.Directory.CreateTempSubdirectory("grimoire-command-").FullName;
            var settings = fixture.TargetSettings();
            settings["Catalog:ImportDirectory"] = directory;
            settings["Catalog:CacheDirectory"] = Path.Combine(directory, "cache");
            var logs = new TestLogCollectorProvider();
            var services = TargetServices.Create(mode, settings, logs);
            var host = new CommandHost(services, directory, logs);
            if (runGuard)
            {
                try
                {
                    await services.GetRequiredService<TargetOneShotGuard>().RunAsync(Cancellation);
                }
                catch
                {
                    await host.DisposeAsync();
                    throw;
                }
            }

            return host;
        }

        public Task<(int Code, string Output, string Error)> SyncAsync(string[] arguments)
        {
            Assert.True(CatalogSyncArguments.TryParse(arguments, out var parsed, out var error), error);
            return SyncAsync(parsed);
        }

        public async Task<(int Code, string Output, string Error)> SyncAsync(CatalogSyncArguments arguments)
        {
            await using var output = new StringWriter();
            await using var error = new StringWriter();
            var code = await Services.GetRequiredService<ICatalogSyncCommand>().RunAsync(arguments, output, error, Cancellation);
            return (code, output.ToString(), error.ToString());
        }

        public async Task<(int Code, string Output, string Error)> JobsAsync(params string[] arguments)
        {
            Assert.True(CatalogJobsArguments.TryParse(arguments, out var parsed, out var parseError), parseError);
            await using var output = new StringWriter();
            await using var error = new StringWriter();
            var code = await Services.GetRequiredService<ICatalogJobsCommand>().RunAsync(parsed, output, error, Cancellation);
            return (code, output.ToString(), error.ToString());
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            Logs.Dispose();
            try
            {
                System.IO.Directory.Delete(Directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }
}
