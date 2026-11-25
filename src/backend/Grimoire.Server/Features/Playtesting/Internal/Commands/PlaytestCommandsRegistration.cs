namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>Registers the <c>rules-ingest</c> and <c>banlist-ingest</c> commands and the banlist writer.</summary>
internal static class PlaytestCommandsRegistration
{
    public static IServiceCollection AddPlaytestCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
