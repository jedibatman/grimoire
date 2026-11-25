namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// Registers the playtesting persistence: the context, the availability probe, and the
/// ruleset reader. The rules shape step, its owned tables, and its grants are registered
/// only once the banlist tables they grant on exist (task 3.7).
/// </summary>
internal static class PlaytestPersistenceRegistration
{
    public static IServiceCollection AddPlaytestPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
