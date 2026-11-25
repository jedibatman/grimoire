namespace Grimoire.Server.Features.Playtesting.Internal.Adapter;

/// <summary>Registers the adapter.</summary>
internal static class PlaytestAdapterRegistration
{
    public static IServiceCollection AddPlaytestAdapter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
