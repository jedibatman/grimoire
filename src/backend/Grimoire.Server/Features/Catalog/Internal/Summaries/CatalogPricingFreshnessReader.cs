using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// <see cref="ICatalogPricingFreshness"/> over <see cref="CatalogFreshnessReader.PricingAsync"/>:
/// the same rule and windows the operator console reports. <see cref="CatalogPricingFreshnessSnapshot.CompletedAt"/>
/// comes from the latest <c>completed</c> refresh in the same order, with the same refresh
/// instant (<c>finished_at</c>, else <c>started_at</c>).
/// </summary>
internal sealed class CatalogPricingFreshnessReader(
    CatalogFreshnessReader freshness,
    IDbContextFactory<CatalogDbContext> contexts) : ICatalogPricingFreshness
{
    public async Task<CatalogPricingFreshnessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var pricing = await freshness.PricingAsync(cancellationToken);

        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var completed = await CatalogPricingAudits.LatestSuccessful(context)
            .Where(static refresh => refresh.Status == CatalogAuditStatuses.Completed)
            .Select(static refresh => (DateTime?)(refresh.FinishedAt ?? refresh.StartedAt))
            .FirstOrDefaultAsync(cancellationToken);

        return new CatalogPricingFreshnessSnapshot(pricing.Status, pricing.LastRefreshedAt)
        {
            CompletedAt = CatalogFreshness.Utc(completed)
        };
    }
}
