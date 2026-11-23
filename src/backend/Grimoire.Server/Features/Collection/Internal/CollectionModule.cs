using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Http;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Collection.Internal;

internal sealed class CollectionModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The collection owns public.cards (design Decision 2): the context on the runtime
        // mode's target connection, the migrate step that creates or verifies it, its
        // adoption by the guard and the fact check, and the gate both transports consult.
        services.AddDbContextFactory<CollectionDbContext>((serviceProvider, options) =>
        {
            CollectionDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<ITargetMigrationStep, CollectionShapeStep>();
        services.AddSingleton(new TargetAdoptedTable("public", "cards"));
        services.AddSingleton<ICollectionStateProbe, CollectionStateProbe>();

        // The published contracts and the services behind both transports.
        services.AddSingleton<CollectionSummaries>();
        services.AddSingleton<ICollectionFaults>(NoCollectionFaults.Instance);
        services.AddSingleton<ICollectionReader, CollectionReader>();
        services.AddSingleton<ICollectionOwnedCopyCounts, CollectionOwnedCopyCounts>();
        services.AddSingleton<ICollectionReadService, CollectionReadService>();
        services.AddSingleton<ICollectionMutationService, CollectionMutationService>();
        services.AddSingleton<CollectionMutationNotifier>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CollectionEndpoints.Map(endpoints);
    }
}
