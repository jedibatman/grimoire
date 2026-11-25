using Grimoire.Server.Features.Playtesting.Internal.Banlists;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Playtesting.Internal.Commands;

/// <summary>Registers the <c>rules-ingest</c> and <c>banlist-ingest</c> commands, their mode delegates, and the banlist writer.</summary>
internal static class PlaytestCommandsRegistration
{
    /// <summary>
    /// The import options bound from <c>Playtesting:ImportDirectory</c>, the rules source
    /// fetcher on its named client (HTTPS only, the 30-second deadline its own, and the
    /// factory's request logging removed so no URL reaches a log), the insert-only banlist
    /// writer, both commands, and the <see cref="RulesIngestModeCommand"/> and
    /// <see cref="BanlistIngestModeCommand"/> delegates the composition root runs. Every
    /// registration is lazy, so a mode that never resolves them pays nothing. Registering twice
    /// changes nothing.
    /// </summary>
    public static IServiceCollection AddPlaytestCommands(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IRulesIngestCommand)))
        {
            return services;
        }

        services.AddOptions<PlaytestImportOptions>().BindConfiguration(PlaytestImportOptions.SectionName);
        services.TryAddSingleton(TimeProvider.System);
        services
            .AddHttpClient(RulesSourceFetcher.HttpClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan)
            .RemoveAllLoggers();
        services.AddSingleton<RulesSourceFetcher>();
        services.AddSingleton<IBanlistSnapshotWriter, BanlistSnapshotWriter>();
        services.AddSingleton<IRulesIngestCommand, RulesIngestCommand>();
        services.AddSingleton<IBanlistIngestCommand, BanlistIngestCommand>();
        services.AddSingleton<RulesIngestModeCommand>(static provider =>
            provider.GetRequiredService<IRulesIngestCommand>().RunModeAsync);
        services.AddSingleton<BanlistIngestModeCommand>(static provider =>
            provider.GetRequiredService<IBanlistIngestCommand>().RunModeAsync);
        return services;
    }
}
