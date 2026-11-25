using Grimoire.Server.Features.Analytics.Internal.Entitlement;
using Grimoire.Server.Features.Analytics.Internal.Http.Admin;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal;

/// <summary>
/// The analytics feature: daily collection value snapshots, the dashboard, product events,
/// console usage, and product access. Analytics publishes no contract and no other feature
/// reads its data; it consumes only the published Accounts, Catalog, Collection, and
/// Operations contracts. Registered so far: the persistence (shape step, owned tables,
/// context, and the analytics gate's state probe), the entitlement services (product access
/// and the <c>grant-analytics</c> command), and the console's product-access routes, which
/// the analytics gate does not cover. The capture service, the retry job kind, and the
/// remaining routes are registered here as each lands.
/// </summary>
internal sealed class AnalyticsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddAnalyticsPersistence();
        services.AddAnalyticsEntitlement();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        AnalyticsProductAccessEndpoints.Map(endpoints);
    }
}
