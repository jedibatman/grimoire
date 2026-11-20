namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// Lane R's composition (migrate-catalog-ingestion-operations task 4.1): as task 4.4 lands,
/// pricing refresh and its <c>catalog.pricing_refresh</c> job kind and daily schedule, refresh
/// signals and the <c>catalog.signal</c> job kind and daily schedule, freshness, and the
/// console read model. <see cref="CatalogModule"/> calls it in every runtime mode;
/// registrations stay lazy, so a mode that never resolves them pays nothing.
/// </summary>
internal static class CatalogRecurringWorkServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogRecurringWork(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services;
    }
}
