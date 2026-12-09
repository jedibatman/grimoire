using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Composition;

namespace Grimoire.Server.Features.Catalog.Internal.CollectionSupport;

/// <summary>The contract the collection's owned counts consume, found by <see cref="CatalogSupportRegistrations"/>.</summary>
internal sealed class CollectionSupportRegistration : ICatalogSupportRegistration
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ICollectionCatalogOraclePrints, CatalogCollectionOraclePrints>();
    }
}
