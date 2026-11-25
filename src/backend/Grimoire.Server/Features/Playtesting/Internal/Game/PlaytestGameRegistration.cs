namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>Registers the session port and the opponent policy.</summary>
internal static class PlaytestGameRegistration
{
    public static IServiceCollection AddPlaytestGame(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
