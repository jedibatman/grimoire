namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>The services of the playtest routes. Registers nothing until the transport lands.</summary>
internal static class PlaytestHttpRegistration
{
    public static IServiceCollection AddPlaytestHttp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
