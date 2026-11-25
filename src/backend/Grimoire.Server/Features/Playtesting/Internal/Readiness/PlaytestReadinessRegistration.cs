namespace Grimoire.Server.Features.Playtesting.Internal.Readiness;

/// <summary>Registers readiness, setup, and the pre-action freshness check.</summary>
internal static class PlaytestReadinessRegistration
{
    /// <summary>
    /// The evaluator, readiness, and freshness check. Each holds no state and reads only through
    /// the published Decks and Catalog contracts and the ruleset reader, so one instance serves
    /// every request.
    /// </summary>
    public static IServiceCollection AddPlaytestReadiness(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<PlaytestReadinessEvaluator>();
        services.AddSingleton<IPlaytestReadiness, PlaytestReadiness>();
        services.AddSingleton<IPlaytestDeckFreshness, PlaytestDeckFreshness>();
        return services;
    }
}
