using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>Registers the <c>playtest-coverage</c> command.</summary>
internal static class PlaytestCoverageRegistration
{
    /// <summary>
    /// The report command, the mode runner, and the <see cref="PlaytestCoverageModeCommand"/>
    /// delegate the composition root runs. The command holds no state and reads only through
    /// the Accounts directory, readiness, and the Catalog stream, so one instance serves the run.
    /// Every registration is lazy, so a mode that never resolves them pays nothing.
    /// </summary>
    public static IServiceCollection AddPlaytestCoverage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IPlaytestCoverageCommand, PlaytestCoverageCommand>();
        services.AddSingleton<PlaytestCoverageModeRunner>();
        services.AddSingleton<PlaytestCoverageModeCommand>(static provider =>
            provider.GetRequiredService<PlaytestCoverageModeRunner>().RunAsync);
        return services;
    }
}
