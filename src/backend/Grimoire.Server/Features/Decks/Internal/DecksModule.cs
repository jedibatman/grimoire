using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;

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

        services.AddSingleton<DeckCommanderValidator>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
