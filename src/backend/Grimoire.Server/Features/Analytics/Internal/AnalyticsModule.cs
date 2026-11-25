using Grimoire.Server.Features.Analytics.Internal.Capture;
using Grimoire.Server.Features.Analytics.Internal.Dashboard;
using Grimoire.Server.Features.Analytics.Internal.Entitlement;
using Grimoire.Server.Features.Analytics.Internal.Events;
using Grimoire.Server.Features.Analytics.Internal.Http.Admin;
using Grimoire.Server.Features.Analytics.Internal.Http.Dashboard;
using Grimoire.Server.Features.Analytics.Internal.Http.Events;
using Grimoire.Server.Features.Analytics.Internal.Http.Usage;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Analytics.Internal.Usage;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal;

/// <summary>
/// The analytics feature: daily collection value snapshots, the dashboard, product events,
/// console usage, and product access. Analytics publishes no contract and no other feature
/// reads its data; it consumes only the published Accounts, Catalog, Collection, and
/// Operations contracts. Registered: the persistence (shape step, owned tables, context, and
/// the analytics gate's state probe), the entitlement services (product access and the
/// <c>grant-analytics</c> command), the capture service and its retry job kind, the
/// dashboard, product events, console usage, and every analytics route. The collection
/// mutation subscriber that captures after each collection write is not registered until
/// the snapshot import has run or been skipped.
/// </summary>
internal sealed class AnalyticsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddAnalyticsPersistence();
        services.AddAnalyticsEntitlement();
        services.AddAnalyticsCapture();
        services.AddAnalyticsDashboard();
        services.AddAnalyticsProductEvents();
        services.AddAnalyticsUsage();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        AnalyticsProductAccessEndpoints.Map(endpoints);
        AnalyticsDashboardEndpoints.Map(endpoints);
        AnalyticsProductEventEndpoints.Map(endpoints);
        AnalyticsUsageEndpoints.Map(endpoints);
    }
}
