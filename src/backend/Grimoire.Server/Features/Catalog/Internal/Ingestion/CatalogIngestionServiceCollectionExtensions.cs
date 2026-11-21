using System.Net;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Scryfall;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// Lane I's composition (migrate-catalog-ingestion-operations task 4.1): the
/// <c>Catalog</c> options, the Scryfall source, source preparation, the seed refresh
/// command, the import engine, the <c>catalog.refresh</c> job kind and weekly snapshot
/// schedule, and bootstrap.
/// <see cref="CatalogModule"/> calls it in every runtime mode; registrations stay lazy, so a
/// mode that never resolves them pays nothing.
/// </summary>
internal static class CatalogIngestionServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogIngestion(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddCatalogSeedRefresh();
        services.TryAddSingleton(static serviceProvider => new CatalogSeedBundle(CatalogSeedDirectory.Resolve(
            serviceProvider.GetRequiredService<IOptions<CatalogIngestionOptions>>().Value.SeedDirectory,
            serviceProvider.GetRequiredService<IHostEnvironment>().ContentRootPath)));
        services.TryAddSingleton<CatalogSourcePreparer>();

        // The import engine (task 4.2): one service behind the catalog.refresh job and
        // catalog-bootstrap, the job kind, and the weekly unforced snapshot schedule.
        services.TryAddSingleton<CatalogImportService>();
        services.TryAddSingleton<ICatalogBootstrapCommand, CatalogBootstrapCommand>();
        services.AddJobKind<CatalogRefreshJobArgs, CatalogRefreshJobHandler>(CatalogJobKinds.Refresh);
        services.AddJobSchedule(CatalogJobKinds.WeeklySnapshotSchedule());

        return services;
    }

    /// <summary>
    /// The database-free part: the <c>Catalog</c> options, the Scryfall source, and the
    /// <c>catalog-seed-refresh</c> command. The seed refresh host registers only this, so every
    /// service it holds resolves without a database (and passes <c>ValidateOnBuild</c>).
    /// </summary>
    public static IServiceCollection AddCatalogSeedRefresh(this IServiceCollection services)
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
        services.TryAddSingleton(static serviceProvider => new CatalogSeedRefreshCommand(
            serviceProvider.GetRequiredService<IScryfallSource>(),
            serviceProvider.GetRequiredService<TimeProvider>(),
            serviceProvider.GetRequiredService<ILogger<CatalogSeedRefreshCommand>>(),
            CatalogSeedRefreshHost.ResolveSymbologyCopyPath(
                serviceProvider.GetRequiredService<IHostEnvironment>().ContentRootPath)));

        return services;
    }
}
