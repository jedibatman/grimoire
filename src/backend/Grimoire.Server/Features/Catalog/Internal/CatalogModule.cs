using Grimoire.Server.Features.Catalog.Internal.Bootstrap;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal;

internal sealed class CatalogModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The bootstrap slice reads through the infrastructure ICatalogReader,
        // which persistence registers; the feature adds no services of its own yet.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CatalogBootstrapEndpoints.Map(endpoints);
    }
}
