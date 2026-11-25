namespace Grimoire.Server.Features.Analytics.Internal.Usage;

/// <summary>
/// The usage service behind <c>GET /app-api/admin/analytics/usage</c> and its two sources,
/// which read only through the analytics context and the Operations job reader.
/// </summary>
internal static class AnalyticsUsageRegistration
{
    public static IServiceCollection AddAnalyticsUsage(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAnalyticsUsageProductEventSource, AnalyticsUsageProductEventSource>();
        services.AddSingleton<IAnalyticsUsageSnapshotSource, AnalyticsUsageSnapshotSource>();
        services.AddSingleton<AnalyticsUsageService>();
        return services;
    }
}
