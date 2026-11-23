using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// <see cref="ICatalogPricingFreshness"/> over <see cref="CatalogFreshnessReader.PricingAsync"/>:
/// the same rule and windows the operator console reports.
/// </summary>
internal sealed class CatalogPricingFreshnessReader(CatalogFreshnessReader freshness) : ICatalogPricingFreshness
{
    public async Task<CatalogPricingFreshnessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var pricing = await freshness.PricingAsync(cancellationToken);
        return new CatalogPricingFreshnessSnapshot(pricing.Status, pricing.LastRefreshedAt);
    }
}
