using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Banlists;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Http;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Reporting;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Decks.Internal;

/// <summary>
/// The decks feature: deck construction, text import, the workspace report, Commander
/// validation, and the banlist reader. It registers its services and browser routes here.
/// </summary>
internal sealed class DecksModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddDbContextFactory<DecksDbContext>((serviceProvider, options) =>
        {
            DecksDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<IMigrationStep, DeckShapeStep>();
        services.AddSingleton(new OwnedTable("public", "decks"));
        services.AddSingleton(new OwnedTable("public", "deck_entries"));
        services.AddSingleton(new OwnedTable("public", "deck_commanders"));
        services.AddSingleton(new OwnedTable("public", "mtg_banlist_snapshots"));
        services.AddSingleton(new OwnedTable("public", "mtg_banlist_entries"));
        services.AddSingleton<IDecksAvailabilityGate, DecksAvailabilityGate>();
        services.AddSingleton<IDeckCommanderBanlistReader, DeckCommanderBanlistReader>();
        services.AddSingleton<ICardCapabilitySupport, CardCapabilitySupport>();
        services.AddSingleton<DeckCommanderValidator>();
        services.AddSingleton<IDeckReportService, DeckReportService>();
        services.TryAddSingleton<IDeckConstructionFaults>(NoDeckConstructionFaults.Instance);
        services.AddSingleton<DeckMutationRunner>();
        services.AddSingleton<DeckImportPreviewBuilder>();
        services.AddSingleton<IDeckWorkspaceReader, DeckWorkspaceReader>();
        services.AddSingleton<IDeckConstructionService, DeckConstructionService>();
        services.AddSingleton<IDeckImportService, DeckImportService>();
        services.AddSingleton<IDeckConstructionReader, DeckConstructionReader>();
        services.AddSingleton<IDeckCommanderValidation, DeckCommanderValidationService>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        DeckEndpoints.Map(endpoints);
    }
}
