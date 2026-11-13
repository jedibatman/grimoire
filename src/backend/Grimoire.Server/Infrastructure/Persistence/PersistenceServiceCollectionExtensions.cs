using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the generic persistence adapters: the platform context, migration and
    /// readiness probes, and the legacy connection provider and required-shape probe.
    /// Feature-owned legacy mappings, readers, and readiness rules register in their
    /// feature modules.
    /// </summary>
    public static IServiceCollection AddTargetPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var platformConnection =
            PersistenceConfiguration.GetRequiredPlatformConnectionString(configuration);
        var legacyConnection =
            PersistenceConfiguration.GetLegacyCatalogConnectionString(configuration);

        services.AddDbContextFactory<PlatformDbContext>(options =>
            PlatformDbContextOptions.Configure(options, platformConnection));
        services.AddSingleton(_ => LegacyCatalogConnectionProvider.Create(legacyConnection));
        services.AddSingleton<ILegacyCatalogConnectionProvider>(serviceProvider =>
            serviceProvider.GetRequiredService<LegacyCatalogConnectionProvider>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IPlatformMigrationRunner, PlatformMigrationRunner>();
        services.AddSingleton<IPlatformReadinessProbe, PlatformReadinessProbe>();
        services.AddSingleton<ILegacyCatalogShapeProbe, LegacyCatalogShapeProbe>();

        return services;
    }
}
