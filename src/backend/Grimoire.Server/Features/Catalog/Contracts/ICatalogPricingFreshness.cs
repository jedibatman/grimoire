namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The pricing freshness states, Phoenix's <c>pricing_refresh_freshness/2</c> statuses.</summary>
public static class CatalogPricingFreshnessStatuses
{
    public const string Fresh = "fresh";
    public const string Stale = "stale";
    public const string Missing = "missing";
}

/// <summary>
/// The latest completed or skipped pricing refresh: its <c>fresh</c>, <c>stale</c>, or
/// <c>missing</c> state and the instant it refreshed, or null when there is none.
/// </summary>
public sealed record CatalogPricingFreshnessSnapshot(string Status, DateTimeOffset? RefreshedAt);

/// <summary>
/// Pricing freshness for other features (migrate-collection design Decision 3), built on
/// ingestion's read-time freshness rule.
/// </summary>
public interface ICatalogPricingFreshness
{
    Task<CatalogPricingFreshnessSnapshot> GetAsync(CancellationToken cancellationToken);
}
