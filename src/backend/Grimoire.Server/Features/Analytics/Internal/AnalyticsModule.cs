using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal;

/// <summary>
/// The analytics feature: daily collection value snapshots, the dashboard, product events,
/// console usage, and product access. Analytics publishes no contract and no other feature
/// reads its data; it consumes only the published Accounts, Catalog, Collection, and
/// Operations contracts. The persistence (shape step, owned tables, context, and the
/// analytics gate's state probe) is registered; the capture service, the retry job kind, and
/// the routes are registered here as each lands.
/// </summary>
internal sealed class AnalyticsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddAnalyticsPersistence();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
