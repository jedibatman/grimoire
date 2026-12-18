using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Portability.ManaBoxCsv;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Collection.Internal;

internal sealed class CollectionModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The collection owns public.cards: the context on the runtime
        // mode's connection, the migrate step that creates or verifies it, its
        // ownership in the fact check, and the gate both transports consult.
        services.AddDbContextFactory<CollectionDbContext>((serviceProvider, options) =>
        {
            CollectionDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<IMigrationStep, CollectionShapeStep>();
        services.AddSingleton(new OwnedTable("public", "cards"));
        services.AddSingleton<ICollectionStateProbe, CollectionStateProbe>();

        // The published contracts and the services behind both transports.
        services.AddSingleton<CollectionSummaries>();
        services.AddSingleton<ICollectionFaults>(NoCollectionFaults.Instance);
        services.AddSingleton<ICollectionReader, CollectionReader>();
        services.AddSingleton<ICollectionOwnedCopyCounts, CollectionOwnedCopyCounts>();
        services.AddSingleton<ICollectionReadService, CollectionReadService>();
        services.AddSingleton<ICollectionMutationService, CollectionMutationService>();

        // The browser lookup reads and the exact add undo, each registered by its own type.
        services.AddSingleton<ICollectionSearchReads, CollectionReadService>();
        services.AddSingleton<ICollectionOwnedCountReads, CollectionOwnedCountReads>();
        services.AddSingleton<ICollectionAddUndo, CollectionMutationService>();
        services.AddSingleton<CollectionMutationNotifier>();

        // The browser-only import: one pipeline, a provider per format, the registry that lists
        // them, and the route constraint built from it (design Decisions 14 and 16).
        services.AddSingleton<CollectionImportResolver>();
        services.AddSingleton<CollectionImportPreviewBuilder>();
        services.AddSingleton<ICollectionImportProvider, ManaBoxCsvImportProvider>();
        services.AddSingleton<ICollectionImportProvider, GrimoireBackupImportProvider>();
        services.AddSingleton<CollectionFormatRegistry>();
        services.AddSingleton<CollectionImportPipeline>();
        services.Configure<RouteOptions>(static options =>
            options.SetParameterPolicy<CollectionImportFormatRouteConstraint>(CollectionImportFormatRouteConstraint.Name));

        // The export on both transports: one pipeline, a provider per format (in the design's
        // format order, which the OpenAPI enums follow), and the export route constraint built
        // from the same registry.
        services.AddSingleton<ICollectionExportProvider, ManaBoxCsvExportProvider>();
        services.AddSingleton<ICollectionExportProvider, GrimoireBackupExportProvider>();
        services.AddSingleton<CollectionExportActivity>();
        services.AddSingleton<ICollectionExportPipeline, CollectionExportPipeline>();
        services.Configure<RouteOptions>(static options =>
            options.SetParameterPolicy<CollectionExportFormatRouteConstraint>(CollectionExportFormatRouteConstraint.Name));
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CollectionEndpoints.Map(endpoints);
        CollectionImportEndpoints.Map(endpoints);
        CollectionExportEndpoints.Map(endpoints);
    }
}
