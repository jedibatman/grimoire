namespace Grimoire.Server.Features.Playtesting.Internal.Adapter;

/// <summary>Registers the adapter. It is pure, so one instance serves every request.</summary>
internal static class PlaytestAdapterRegistration
{
    public static IServiceCollection AddPlaytestAdapter(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton<IPlaytestAdapter, PlaytestAdapter>();
        return services;
    }
}
