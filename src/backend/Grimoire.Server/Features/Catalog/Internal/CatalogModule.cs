using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Bootstrap;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal;

internal sealed class CatalogModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The catalog owns its legacy mapping, readiness rule, inspection, and reader.
        // Infrastructure supplies the legacy connection and required-shape probe.
        services.AddSingleton<LegacyCatalogDbContextFactory>();
        services.AddSingleton<IDbContextFactory<LegacyCatalogDbContext>>(serviceProvider =>
            serviceProvider.GetRequiredService<LegacyCatalogDbContextFactory>());
        services.AddSingleton<ILegacyCatalogObservationProbe, LegacyCatalogObservationProbe>();
        services.AddSingleton<ICatalogStateProbe, CatalogStateProbe>();
        services.AddSingleton<ILegacyCatalogInspectionRunner, LegacyCatalogInspectionRunner>();
        services.AddSingleton<ICatalogReader, CatalogReader>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CatalogBootstrapEndpoints.Map(endpoints);
    }
}
