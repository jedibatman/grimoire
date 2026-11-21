using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Grimoire.Server.Features.Catalog.Internal.Signals;
using Grimoire.Server.Features.Operations.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// Lane R's composition (migrate-catalog-ingestion-operations tasks 4.1 and 4.4): pricing
/// refresh with its <c>catalog.pricing_refresh</c> job kind and daily schedule, refresh signals
/// with the <c>catalog.signal</c> job kind and daily schedule, freshness, the refresh job
/// summaries, the stale scan, and the console read model. <see cref="CatalogModule"/> calls it
/// in every runtime mode; registrations stay lazy, so a mode that never resolves them pays
/// nothing. The Scryfall source and the <c>Catalog</c> options come from Lane I's
/// <c>AddCatalogIngestion()</c>. The evaluator and the evidence reader are registered with
/// <c>TryAdd</c>, so a test registered first replaces them.
/// </summary>
internal static class CatalogRecurringWorkServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogRecurringWork(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(TimeProvider.System);

        services.TryAddSingleton<CatalogPricingRefresher>();
        services.AddJobKind<CatalogPricingRefreshJobArgs, CatalogPricingRefreshJobHandler>(CatalogJobKinds.PricingRefresh);
        services.AddJobSchedule(CatalogJobKinds.DailyPricingSchedule());

        services.TryAddSingleton<ICatalogSignalEvaluator, CatalogSignalEvaluator>();
        services.TryAddSingleton<CatalogSignalRunner>();
        services.AddJobKind<CatalogSignalJobArgs, CatalogSignalJobHandler>(CatalogJobKinds.Signal);
        services.AddJobSchedule(CatalogJobKinds.DailySignalSchedule());

        services.TryAddSingleton<CatalogFreshnessReader>();
        services.TryAddSingleton<CatalogRefreshJobSummaries>();
        services.TryAddSingleton<ICatalogSignalEvidenceReader, CatalogSignalEvidenceReader>();
        services.TryAddSingleton<CatalogStaleRefreshScan>();
        services.TryAddSingleton<CatalogConsoleReadModel>();

        return services;
    }
}
