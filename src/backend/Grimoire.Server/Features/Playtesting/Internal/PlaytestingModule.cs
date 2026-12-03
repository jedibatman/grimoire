using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Commands;
using Grimoire.Server.Features.Playtesting.Internal.Coverage;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Glossary;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;

namespace Grimoire.Server.Features.Playtesting.Internal;

/// <summary>
/// The playtesting feature: the Commander playtester's in-process sessions, readiness, the
/// table adapter, the session port and AI, the ruleset tables, the ingest and coverage
/// commands, the <c>/app-api/playtests/**</c> routes, and the mechanic glossary's
/// <c>/app-api/rules/mtg/mechanics</c> routes. Playtesting publishes no contract
/// and no other feature depends on it; it consumes only the published Accounts, Catalog, and
/// Decks contracts and the rules library. Each area registers itself; only the <c>web</c>
/// mode registers the session store.
/// </summary>
internal sealed class PlaytestingModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddPlaytestPersistence();
        services.AddPlaytestSessions();
        services.AddPlaytestAdapter();
        services.AddPlaytestGame();
        services.AddPlaytestReadiness();
        services.AddPlaytestCommands();
        services.AddPlaytestCoverage();
        services.AddPlaytestHttp();
        services.AddPlaytestGlossary();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        PlaytestEndpoints.Map(endpoints);
        GlossaryEndpoints.Map(endpoints);
    }
}
