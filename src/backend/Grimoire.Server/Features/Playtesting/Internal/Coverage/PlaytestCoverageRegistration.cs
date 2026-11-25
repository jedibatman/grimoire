namespace Grimoire.Server.Features.Playtesting.Internal.Coverage;

/// <summary>Registers the <c>playtest-coverage</c> command.</summary>
internal static class PlaytestCoverageRegistration
{
    public static IServiceCollection AddPlaytestCoverage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
