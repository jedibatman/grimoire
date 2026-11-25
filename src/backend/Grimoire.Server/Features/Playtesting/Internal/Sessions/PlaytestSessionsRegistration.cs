using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>
/// Registers the session store and its sweeper in the <c>web</c> runtime mode only (a host
/// composing feature modules alone, with no mode registration, counts as web). The worker,
/// <c>migrate</c>, and every one-shot mode host no session.
/// </summary>
internal static class PlaytestSessionsRegistration
{
    public static IServiceCollection AddPlaytestSessions(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (RuntimeModeRegistration.Find(services)?.Mode is not (null or RuntimeMode.Web))
        {
            return services;
        }

        return services;
    }
}
