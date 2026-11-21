using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Operations.Internal;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// Which hosted work each runtime mode registers (design Decision 5): only the worker starts
/// the scheduler, through its gated hosted service and reconciler, and it runs none of the
/// web mode's hosted services; web and the command modes never start a scheduler; the
/// command modes and build-time document generation register no Operations hosted work.
/// </summary>
public sealed class OperationsModeRegistrationTests
{
    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["ConnectionStrings:Platform"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=target_web;Password=unused",
        ["ConnectionStrings:PlatformMigrations"] = "Host=127.0.0.1;Port=1;Database=grimoire_unreachable;Username=target_migrator;Password=unused",
        ["Target:Platform:WebRole"] = PostgreSqlFixture.TargetWeb
    };

    [Fact]
    public async Task WorkerRunsOnlyReadinessAndOperationsHostedServicesWithA25SecondShutdown()
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Worker, Settings);

        // Besides the framework's Data Protection key-ring warm-up, only the readiness monitor
        // and the Operations services: no Accounts pruning or other web-side work.
        var hosted = HostedTypes(services);
        Assert.Equal(
            [typeof(TargetReadinessMonitor), typeof(OperationsWorkerService), typeof(JobReconciler)],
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
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, Settings);

        var hosted = HostedTypes(services);
        Assert.Contains(hosted, static type => type.Name == "AccountsPruningService");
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
    [InlineData(TargetRuntimeMode.Migrate)]
    [InlineData(TargetRuntimeMode.PromoteAdmin)]
    [InlineData(TargetRuntimeMode.CatalogBootstrap)]
    [InlineData(TargetRuntimeMode.CatalogSync)]
    [InlineData(TargetRuntimeMode.Jobs)]
    public async Task CommandModesRegisterNoHostedWorkAndCannotStartTheScheduler(TargetRuntimeMode mode)
    {
        await using var services = TargetServices.Create(mode, Settings);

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
        await using var services = TargetServices.Create(TargetRuntimeMode.Migrate, Settings);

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
        collection.AddTargetPersistence(configuration, TargetRuntimeMode.Worker, documentGeneration: true);
        collection.AddFeatureModules();
        await using var services = collection.BuildServiceProvider();

        var hosted = HostedTypes(services);
        Assert.DoesNotContain(typeof(OperationsWorkerService), hosted);
        Assert.DoesNotContain(typeof(JobReconciler), hosted);
        Assert.DoesNotContain(typeof(TargetReadinessMonitor), hosted);
    }

    private static Type[] HostedTypes(IServiceProvider services) =>
        [.. services.GetServices<IHostedService>().Select(static service => service.GetType())];
}
