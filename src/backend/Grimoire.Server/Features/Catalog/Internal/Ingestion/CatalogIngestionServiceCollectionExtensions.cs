using System.Net;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Lane I's composition (migrate-catalog-ingestion-operations task 4.1): the
/// <c>Catalog</c> options, the Scryfall source, source preparation, and the seed refresh
/// command, and, as the rest of tasks 4.2 and 4.3 land, the import engine, the
/// <c>catalog.refresh</c> job kind and weekly snapshot schedule, and bootstrap.
/// <see cref="CatalogModule"/> calls it in every runtime mode; registrations stay lazy, so a
/// mode that never resolves them pays nothing.
/// </summary>
internal static class CatalogIngestionServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogIngestion(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<CatalogIngestionOptions>().BindConfiguration(CatalogIngestionOptions.SectionName);
        services.TryAddSingleton(TimeProvider.System);

        services
            .AddHttpClient(ScryfallHttpSource.HttpClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true
            });
        services.TryAddSingleton<IScryfallSource, ScryfallHttpSource>();

        services.TryAddSingleton(static serviceProvider => new CatalogSeedBundle(CatalogSeedDirectory.Resolve(
            serviceProvider.GetRequiredService<IOptions<CatalogIngestionOptions>>().Value.SeedDirectory,
            serviceProvider.GetRequiredService<IHostEnvironment>().ContentRootPath)));
        services.TryAddSingleton<CatalogSourcePreparer>();
        services.TryAddSingleton(static serviceProvider => new CatalogSeedRefreshCommand(
            serviceProvider.GetRequiredService<IScryfallSource>(),
            serviceProvider.GetRequiredService<TimeProvider>(),
            serviceProvider.GetRequiredService<ILogger<CatalogSeedRefreshCommand>>(),
            Path.Combine(
                serviceProvider.GetRequiredService<IHostEnvironment>().ContentRootPath,
                CatalogSeedRefreshCommand.SymbologyCopyRelativePath)));

        return services;
    }
}
