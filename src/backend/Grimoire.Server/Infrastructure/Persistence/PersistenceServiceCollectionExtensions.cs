using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the generic persistence adapters for <paramref name="mode"/>: the
    /// target-database connection the platform context, feature contexts, and Data
    /// Protection key ring bind to, the readiness gate and its gate-aware interceptor,
    /// the target-database guard, the migration runner, readiness, and the legacy
    /// connection provider and required-shape probe. Feature-owned mappings, steps,
    /// and checks register in their feature modules.
    /// </summary>
    /// <remarks>
    /// <c>migrate</c> binds to <c>ConnectionStrings:PlatformMigrations</c>, the
    /// migration role, and resolves it only when the run starts, so the runner reports
    /// a missing migration connection before a missing web role. Every other mode binds
    /// to <c>ConnectionStrings:Platform</c>, the web role, and requires it here.
    /// With <paramref name="documentGeneration"/> (build-time OpenAPI generation), no
    /// hosted service and no key-ring access reaches a database: the readiness monitor
    /// is not hosted and the Data Protection key ring stays in memory.
    /// </remarks>
    public static IServiceCollection AddTargetPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        TargetRuntimeMode mode,
        bool documentGeneration = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (mode == TargetRuntimeMode.Migrate)
        {
            services.AddSingleton(_ => new TargetPlatformConnection(
                mode,
                PersistenceConfiguration.PlatformMigrationsConnectionName,
                PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(configuration)));
        }
        else
        {
            var platformConnection = new TargetPlatformConnection(
                mode,
                PersistenceConfiguration.PlatformConnectionName,
                PersistenceConfiguration.GetRequiredPlatformConnectionString(configuration));
            services.AddSingleton(platformConnection);
        }

        var legacyConnection =
            PersistenceConfiguration.GetLegacyCatalogConnectionString(configuration);

        services.AddSingleton<TargetReadinessGate>();
        services.AddSingleton<ITargetReadinessGate>(serviceProvider =>
            serviceProvider.GetRequiredService<TargetReadinessGate>());
        services.AddSingleton(serviceProvider => ReadOnlyCommandInterceptor.ForGate(
            serviceProvider.GetRequiredService<ITargetReadinessGate>()));

        services.AddDbContextFactory<PlatformDbContext>((serviceProvider, options) =>
        {
            PlatformDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton(_ => LegacyCatalogConnectionProvider.Create(legacyConnection));
        services.AddSingleton<ILegacyCatalogConnectionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<LegacyCatalogConnectionProvider>());
        services.AddPlatformDataProtection(documentGeneration);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<TargetDatabaseGuard>();
        services.AddSingleton<TargetOneShotGuard>();
        services.AddSingleton<IPlatformMigrationRunner, PlatformMigrationRunner>();
        services.AddSingleton<TargetReadinessMonitor>();
        services.AddSingleton<IPlatformReadinessProbe, PlatformReadinessProbe>();
        services.AddSingleton<ILegacyCatalogShapeProbe, LegacyCatalogShapeProbe>();

        if (mode == TargetRuntimeMode.Web && !documentGeneration)
        {
            // The first readiness pass runs at host start: a refused database fails
            // startup; an unreachable or pending one starts not-ready and keeps polling.
            services.AddHostedService(serviceProvider =>
                serviceProvider.GetRequiredService<TargetReadinessMonitor>());
        }

        return services;
    }
}
