using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal;

/// <summary>
/// The analytics feature (migrate-analytics design Decision 4): daily collection value
/// snapshots, the dashboard, product events, usage, and product access. Analytics publishes
/// no contract; it consumes only the published Collection, Catalog, Accounts, and Operations
/// contracts. Services and routes are registered here as each slice lands.
/// </summary>
internal sealed class AnalyticsModule : IFeatureModule
{
    public void AddServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
    }
}
