namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>Registers the session port and the opponent policy. Both are pure, so one instance serves every session.</summary>
internal static class PlaytestGameRegistration
{
    public static IServiceCollection AddPlaytestGame(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IPlaytestOpponentPolicy, OpponentPolicy>();
        services.AddSingleton<IPlaytestSession, PlaytestSession>();
        return services;
    }
}
