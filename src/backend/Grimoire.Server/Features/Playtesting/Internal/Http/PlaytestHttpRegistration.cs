using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>
/// The services of the playtest routes. The transport composes the session store, so it is
/// registered in the <c>web</c> runtime mode only, like the store (a host composing feature
/// modules alone, with no mode registration, counts as web).
/// </summary>
internal static class PlaytestHttpRegistration
{
    public static IServiceCollection AddPlaytestHttp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (RuntimeModeRegistration.Find(services)?.Mode is not (null or RuntimeMode.Web))
        {
            return services;
        }

        services.AddSingleton<PlaytestTransport>();
        return services;
    }
}
