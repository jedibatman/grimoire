namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The analytics event block, <c>2000</c>–<c>2099</c> (migrate-analytics design
/// Decision 17), reserved in Slice 2 before any event exists:
/// <list type="bullet">
/// <item><c>2000</c>–<c>2009</c>, the shape step and the identity version 2 upgrade.</item>
/// <item><c>2010</c>–<c>2029</c>, snapshot capture and its retry job.</item>
/// <item><c>2030</c>–<c>2039</c>, the dashboard.</item>
/// <item><c>2040</c>–<c>2049</c>, product events.</item>
/// <item><c>2050</c>–<c>2059</c>, product access.</item>
/// <item><c>2060</c>–<c>2069</c>, usage.</item>
/// <item><c>2070</c>–<c>2079</c>, the <c>grant-analytics</c> command.</item>
/// <item><c>2080</c>–<c>2099</c>, reserved: no event may use them.</item>
/// </list>
/// Events never carry an email, card name, set code, collector number, note, print, card,
/// or owner identifier (outside the product-access rows), a monetary amount, an event
/// metadata value, a request body, or connection details.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    /// <summary>The first event id of the analytics block.</summary>
    internal const int AnalyticsFirstEventId = 2000;

    /// <summary>The last event id of the analytics block.</summary>
    internal const int AnalyticsLastEventId = 2099;

    internal const int AnalyticsShapeFirstEventId = 2000;
    internal const int AnalyticsShapeLastEventId = 2009;
    internal const int AnalyticsCaptureFirstEventId = 2010;
    internal const int AnalyticsCaptureLastEventId = 2029;
    internal const int AnalyticsDashboardFirstEventId = 2030;
    internal const int AnalyticsDashboardLastEventId = 2039;
    internal const int AnalyticsProductEventFirstEventId = 2040;
    internal const int AnalyticsProductEventLastEventId = 2049;
    internal const int AnalyticsProductAccessFirstEventId = 2050;
    internal const int AnalyticsProductAccessLastEventId = 2059;
    internal const int AnalyticsUsageFirstEventId = 2060;
    internal const int AnalyticsUsageLastEventId = 2069;
    internal const int AnalyticsGrantFirstEventId = 2070;
    internal const int AnalyticsGrantLastEventId = 2079;
}
