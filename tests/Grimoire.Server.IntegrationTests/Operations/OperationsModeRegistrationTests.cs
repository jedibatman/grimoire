using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Operations.Internal;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Which hosted work each runtime mode registers: only the worker starts
/// the scheduler, through its gated hosted service and reconciler, and it runs none of the
/// web mode's hosted services; web and the command modes never start a scheduler; the
/// command modes and build-time document generation register no Operations hosted work. Only
/// the web mode warms the support manifest: the worker never reads it, and
/// <c>playtest-coverage</c> loads it in <c>Program</c>.
/// </summary>
public sealed class OperationsModeRegistrationTests
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["ConnectionStrings:Platform"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=grimoire_web;Password=unused",
        ["ConnectionStrings:PlatformMigrations"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=grimoire_migrator;Password=unused",
        ["Platform:WebRole"] = PostgreSqlFixture.WebRole
    };

    [Fact]
    public async Task WorkerRunsOnlyReadinessAndOperationsHostedServicesWithA25SecondShutdown()
    {
        await using var services = ServerServices.Create(RuntimeMode.Worker, Settings);

        // Besides the framework's Data Protection key-ring warm-up, only the readiness monitor
        // and the Operations services: no Accounts pruning or other web-side work.
        var hosted = HostedTypes(services);
        Assert.Equal(
            [typeof(ReadinessMonitor), typeof(OperationsWorkerService), typeof(JobReconciler)],
            hosted.Where(static type => type.Namespace?.StartsWith("Grimoire.", StringComparison.Ordinal) == true));
        Assert.All(
            hosted.Where(static type => type.Namespace?.StartsWith("Grimoire.", StringComparison.Ordinal) != true),
            static type => Assert.Equal("Microsoft.AspNetCore.DataProtection.Internal", type.Namespace));
        Assert.Equal(OperationsModule.WorkerShutdownTimeout, services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);
        Assert.Equal(TimeSpan.FromSeconds(25), OperationsModule.WorkerShutdownTimeout);
    }

    [Fact]
    public async Task WebRegistersNoOperationsHostedWorkAndCannotStartTheScheduler()
    {
        await using var services = ServerServices.Create(RuntimeMode.Web, Settings);

        var hosted = HostedTypes(services);
        Assert.Contains(hosted, static type => type.Name == "AccountsPruningService");
        Assert.Contains(typeof(CatalogSupportManifestWarmup), hosted);
        Assert.DoesNotContain(typeof(OperationsWorkerService), hosted);
        Assert.DoesNotContain(typeof(JobReconciler), hosted);

        var scheduler = services.GetRequiredService<OperationsScheduler>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.StartAsync(TestContext.Current.CancellationToken));
        Assert.False(scheduler.IsStarted);
    }

    /// <summary>
    /// The one-shot command modes register no Grimoire hosted work at all: no Operations
    /// worker or reconciler, no readiness monitor, and no web-side work such as Accounts
    /// pruning. Their host never runs, and none of them can start the scheduler.
    /// </summary>
    [Theory]
    [InlineData(RuntimeMode.Migrate)]
    [InlineData(RuntimeMode.PromoteAdmin)]
    [InlineData(RuntimeMode.GrantAnalytics)]
    [InlineData(RuntimeMode.CatalogBootstrap)]
    [InlineData(RuntimeMode.CatalogSync)]
    [InlineData(RuntimeMode.Jobs)]
    [InlineData(RuntimeMode.RulesIngest)]
    [InlineData(RuntimeMode.BanlistIngest)]
    [InlineData(RuntimeMode.PlaytestCoverage)]
    public async Task CommandModesRegisterNoHostedWorkAndCannotStartTheScheduler(RuntimeMode mode)
    {
        await using var services = ServerServices.Create(mode, Settings);

        var hosted = HostedTypes(services);
        Assert.DoesNotContain(typeof(OperationsWorkerService), hosted);
        Assert.DoesNotContain(typeof(JobReconciler), hosted);
        Assert.DoesNotContain(hosted, static type => type.Namespace?.StartsWith("Grimoire.", StringComparison.Ordinal) == true);

        var scheduler = services.GetRequiredService<OperationsScheduler>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => scheduler.StartAsync(TestContext.Current.CancellationToken));
        Assert.False(scheduler.IsStarted);
    }

    [Fact]
    public async Task MigrateNeverResolvesTheScheduler()
    {
        await using var services = ServerServices.Create(RuntimeMode.Migrate, Settings);

        await Assert.ThrowsAsync<InvalidOperationException>(
            async () => await services.GetRequiredService<OperationsScheduler>().GetAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task WorkerDocumentGenerationRegistersNoHostedWork()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton<IConfiguration>(configuration);
        collection.AddPersistence(configuration, RuntimeMode.Worker, documentGeneration: true);
        collection.AddFeatureModules();
        await using var services = collection.BuildServiceProvider();

        var hosted = HostedTypes(services);
        Assert.DoesNotContain(typeof(OperationsWorkerService), hosted);
        Assert.DoesNotContain(typeof(JobReconciler), hosted);
        Assert.DoesNotContain(typeof(ReadinessMonitor), hosted);
        Assert.DoesNotContain(typeof(CatalogSupportManifestWarmup), hosted);
    }

    /// <summary>
    /// Web document generation builds the app without serving it, so it loads no support
    /// manifest: the warm-up is the one hosted service that reads the file, and it is absent.
    /// </summary>
    [Fact]
    public async Task WebDocumentGenerationRegistersNoSupportManifestWarmup()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(Settings).Build();
        var collection = new ServiceCollection();
        collection.AddLogging();
        collection.AddSingleton<IConfiguration>(configuration);
        collection.AddPersistence(configuration, RuntimeMode.Web, documentGeneration: true);
        collection.AddFeatureModules();
        await using var services = collection.BuildServiceProvider();

        Assert.DoesNotContain(typeof(CatalogSupportManifestWarmup), HostedTypes(services));
    }

    private static Type[] HostedTypes(IServiceProvider services) =>
        [.. services.GetServices<IHostedService>().Select(static service => service.GetType())];
}
