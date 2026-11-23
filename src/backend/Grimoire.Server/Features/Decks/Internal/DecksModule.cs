using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Decks.Internal;

/// <summary>
/// The decks feature (migrate-decks-and-import design Decision 4): deck construction, text
/// import, the workspace report, Commander validation, and the banlist reader. Services and
/// routes are registered here as each slice lands.
/// </summary>
internal sealed class DecksModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
