using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Glossary;

/// <summary>
/// The services of the glossary routes: the read service and its one-entry model cache. They are
/// registered in the <c>web</c> runtime mode only, the one mode that maps the routes (a host
/// composing feature modules alone, with no mode registration, counts as web).
/// </summary>
internal static class GlossaryRegistration
{
    public static IServiceCollection AddPlaytestGlossary(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (RuntimeModeRegistration.Find(services)?.Mode is not (null or RuntimeMode.Web))
        {
            return services;
        }

        services.AddSingleton<GlossaryModelCache>();
        services.AddSingleton<GlossaryReadService>();
        return services;
    }
}
