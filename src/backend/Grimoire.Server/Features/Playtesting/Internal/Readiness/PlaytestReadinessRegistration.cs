namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>Registers readiness, setup, and the pre-action freshness check.</summary>
internal static class PlaytestReadinessRegistration
{
    public static IServiceCollection AddPlaytestReadiness(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
