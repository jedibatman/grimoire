using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Admin;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal;

internal sealed class CatalogModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The catalog owns its six target tables: the context on the runtime mode's
        // target connection, the migrate step that creates, upgrades, or verifies them,
        // their adoption by the guard and the fact check, and the readiness rule.
        services.AddDbContextFactory<CatalogDbContext>((serviceProvider, options) =>
        {
            CatalogDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<TargetPlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<ITargetMigrationStep, CatalogShapeStep>();
        foreach (var table in CatalogShape.QualifiedTableNames)
        {
            var parts = table.Split('.');
            services.AddSingleton(new TargetAdoptedTable(parts[0], parts[1]));
        }

        services.AddSingleton<ICatalogObservationProbe, CatalogObservationProbe>();
        services.AddSingleton<CatalogReadiness>();
        services.AddSingleton<ICatalogReadiness>(serviceProvider =>
            serviceProvider.GetRequiredService<CatalogReadiness>());
        services.AddSingleton<ICatalogReadinessInvalidation>(serviceProvider =>
            serviceProvider.GetRequiredService<CatalogReadiness>());
        services.AddSingleton<ICatalogStateProbe, CatalogStateProbe>();

        // The catalog read API: one read service behind both transports.
        services.AddSingleton<ICatalogReadService, CatalogReadService>();
        services.AddSingleton<IDisplayLocaleResolver, DisplayLocaleResolver>();

        // The contracts the collection consumes (migrate-collection design Decision 3).
        services.AddSingleton<ICatalogPrintLookup, CatalogPrintLookup>();
        services.AddSingleton<ICatalogDisplayFormatting, CatalogDisplayFormatting>();
        services.AddSingleton<ICatalogPricingFreshness, CatalogPricingFreshnessReader>();

        // Catalog operations (task 4.1): each Slice 4 lane composes its own services,
        // job kinds, and schedules behind one call, so neither edits this module.
        services.AddCatalogIngestion();
        services.AddCatalogRecurringWork();

        // The administrator transports and commands (task 5.1), composed the same way.
        services.AddCatalogAdmin();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CatalogEndpoints.Map(endpoints);
        CatalogAdminEndpoints.Map(endpoints);
    }
}
