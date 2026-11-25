namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The pricing freshness states.</summary>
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
public sealed record CatalogPricingFreshnessSnapshot(string Status, DateTimeOffset? RefreshedAt)
{
    /// <summary>
    /// The instant the latest <c>completed</c> refresh finished, ignoring skipped ones: the
    /// last time prices could have changed. Null when no refresh has completed.
    /// </summary>
    public DateTimeOffset? CompletedAt { get; init; }
}

/// <summary>
/// Pricing freshness for other features, built on
/// ingestion's read-time freshness rule.
/// </summary>
public interface ICatalogPricingFreshness
{
    Task<CatalogPricingFreshnessSnapshot> GetAsync(CancellationToken cancellationToken);
}
