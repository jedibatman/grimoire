using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>Registers the <c>playtest-coverage</c> command.</summary>
internal static class PlaytestCoverageRegistration
{
    public static IServiceCollection AddPlaytestCoverage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // The mode's composition-root entry point; the report command itself registers with
        // the coverage implementation.
        services.AddSingleton<PlaytestCoverageModeRunner>();
        services.AddSingleton<PlaytestCoverageModeCommand>(static provider =>
            provider.GetRequiredService<PlaytestCoverageModeRunner>().RunAsync);
        return services;
    }
}
