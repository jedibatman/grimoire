using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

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

        services.TryAddSingleton(TimeProvider.System);
        services
            .AddOptions<PlaytestSessionOptions>()
            .BindConfiguration(PlaytestSessionOptions.SectionName)
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PlaytestSessionOptions>, PlaytestSessionOptionsValidator>();

        // By implementation type, never a factory, so the registration names the store.
        services.AddSingleton<PlaytestSessionSweepTargets>();
        services.AddSingleton(typeof(IPlaytestSessionStore<>), typeof(PlaytestSessionStore<>));
        services.AddHostedService<PlaytestSessionSweeper>();

        return services;
    }
}
