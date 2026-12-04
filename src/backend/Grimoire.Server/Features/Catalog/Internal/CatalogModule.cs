using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Admin;
using Grimoire.Server.Features.Catalog.Internal.Composition;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.Features.Catalog.Internal.Seed;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Catalog.Internal;

internal sealed class CatalogModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The catalog owns its six tables: the context on the runtime mode's
        // connection, the migrate step that creates, upgrades, or verifies them,
        // their ownership in the fact check, and the readiness rule.
        services.AddDbContextFactory<CatalogDbContext>((serviceProvider, options) =>
        {
            CatalogDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<IMigrationStep, CatalogShapeStep>();
        foreach (var table in CatalogShape.QualifiedTableNames)
        {
            var parts = table.Split('.');
            services.AddSingleton(new OwnedTable(parts[0], parts[1]));
        }

        services.AddSingleton<ICatalogObservationProbe, CatalogObservationProbe>();
        services.AddSingleton<CatalogReadiness>();
        services.AddSingleton<ICatalogReadiness>(serviceProvider =>
            serviceProvider.GetRequiredService<CatalogReadiness>());
        services.AddSingleton<ICatalogReadinessInvalidation>(serviceProvider =>
            serviceProvider.GetRequiredService<CatalogReadiness>());
        services.AddSingleton<ICatalogStateProbe, CatalogStateProbe>();

        // The catalog read API: one read service behind both transports, with the keyword
        // spelling cache its keyword filter reads. The mechanic support contract runs the same
        // service's keyword browse.
        services.AddSingleton<CatalogKeywordSpellings>();
        services.AddSingleton<CatalogReadService>();
        services.AddSingleton<ICatalogReadService>(static serviceProvider => serviceProvider.GetRequiredService<CatalogReadService>());
        services.AddSingleton<IDisplayLocaleResolver, DisplayLocaleResolver>();

        // The contracts the collection consumes.
        services.AddSingleton<ICatalogPrintLookup, CatalogPrintLookup>();
        services.AddSingleton<ICatalogDisplayFormatting, CatalogDisplayFormatting>();
        services.AddSingleton<ICatalogPricingFreshness, CatalogPricingFreshnessReader>();

        // The contracts decks and playtesting consume: import resolution, deck card facts,
        // the Commander-legal card stream, and the Oracle name lookup.
        services.AddSingleton<ICatalogImportResolver, CatalogImportResolver>();
        services.AddSingleton<CatalogDeckCards>();
        services.AddSingleton<ICatalogDeckCards>(static serviceProvider => serviceProvider.GetRequiredService<CatalogDeckCards>());
        services.AddCatalogPlaytestSupport();

        // Catalog operations: ingestion and recurring work each compose their own services,
        // job kinds, and schedules behind one call.
        services.AddCatalogIngestion();
        services.AddCatalogRecurringWork();

        // The rules support manifest, read from the seed directory once per process. Only the
        // web host warms it up as it starts; the worker never reads it, and playtest-coverage
        // loads it in Program before it runs. Document generation serves no request, so it
        // skips the read.
        services.TryAddSingleton<CatalogSupportManifestLoader>();
        services.TryAddSingleton<ICatalogSupportManifest>(static serviceProvider =>
            serviceProvider.GetRequiredService<CatalogSupportManifestLoader>());
        if (RuntimeModeRegistration.Find(services) is null or { Mode: RuntimeMode.Web, DocumentGeneration: false })
        {
            services.AddHostedService<CatalogSupportManifestWarmup>();
        }

        // The rules support read: one card's support through the deck card facts query and the
        // bundle's own decision; the format snapshot, built once per completed import, behind
        // IRulesSupportReads; the setting that starts its build with the web host; and the one
        // read service both transports' rules support routes call.
        services.AddSingleton<IRulesSupportCardReads>(static serviceProvider => serviceProvider.GetRequiredService<CatalogDeckCards>());
        services.AddSingleton<CardRulesSupportReader>();
        services.AddOptions<RulesSupportOptions>().BindConfiguration(RulesSupportOptions.SectionName);
        services.TryAddSingleton<IRulesSupportCardSource, CatalogRulesSupportCards>();
        services.AddSingleton<RulesSupportSnapshots>();
        services.AddSingleton<IRulesSupportReads>(static serviceProvider => serviceProvider.GetRequiredService<RulesSupportSnapshots>());
        services.AddSingleton<RulesSupportReadService>();

        // The administrator transports and commands, composed the same way.
        services.AddCatalogAdmin();

        // Each consumer-support area added since registers itself through its own
        // ICatalogSupportRegistration, found here in ordinal type-name order; the registrations
        // above stay until a change needs to edit them.
        services.AddCatalogSupportRegistrations(typeof(CatalogModule).Assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        CatalogEndpoints.Map(endpoints);
        CatalogAdminEndpoints.Map(endpoints);
    }
}
