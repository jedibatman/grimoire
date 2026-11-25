namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>
/// The <c>/app-api/playtests/**</c> routes. None is mapped until the transport lands, so the
/// application API is unchanged.
/// </summary>
internal static class PlaytestEndpoints
{
    public static void Map(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
