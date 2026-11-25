namespace Grimoire.Server.Features.Analytics.Internal.Events;

/// <summary>
/// The product-event recorder behind <c>POST /app-api/analytics/events</c>. It writes only
/// through the analytics context, after the analytics gate.
/// </summary>
internal static class AnalyticsProductEventRegistration
{
    public static IServiceCollection AddAnalyticsProductEvents(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<AnalyticsProductEventRecorder>();
        return services;
    }
}
