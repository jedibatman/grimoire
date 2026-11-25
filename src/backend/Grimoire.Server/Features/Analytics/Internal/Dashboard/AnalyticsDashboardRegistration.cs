namespace Grimoire.Server.Features.Analytics.Internal.Dashboard;

/// <summary>
/// The dashboard read model. It needs the analytics persistence, the capture service
/// (<see cref="Capture.IAnalyticsSnapshotCapture"/>, registered by the capture area), and the
/// Catalog display and pricing-freshness contracts; it registers none of them. Scoped, so it
/// may depend on a capture service of any lifetime. Registering twice changes nothing.
/// </summary>
internal static class AnalyticsDashboardRegistration
{
    public static IServiceCollection AddAnalyticsDashboard(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor => descriptor.ServiceType == typeof(AnalyticsDashboardService)))
        {
            return services;
        }

        services.AddScoped<AnalyticsDashboardService>();
        return services;
    }
}
