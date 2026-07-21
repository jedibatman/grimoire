using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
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
        services.AddSingleton<LegacyCatalogDbContextFactory>();
        services.AddSingleton<IDbContextFactory<LegacyCatalogDbContext>>(serviceProvider =>
            serviceProvider.GetRequiredService<LegacyCatalogDbContextFactory>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<IPlatformMigrationRunner, PlatformMigrationRunner>();
        services.AddSingleton<IPlatformReadinessProbe, PlatformReadinessProbe>();
        services.AddSingleton<ILegacyCatalogShapeProbe, LegacyCatalogShapeProbe>();
        services.AddSingleton<ILegacyCatalogObservationProbe, LegacyCatalogObservationProbe>();
        services.AddSingleton<ICatalogStateProbe, CatalogStateProbe>();
        services.AddSingleton<ILegacyCatalogInspectionRunner, LegacyCatalogInspectionRunner>();
        services.AddSingleton<ICatalogReader, CatalogReader>();

        return services;
    }
}
