using Grimoire.Server.Features.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Catalog.Internal.PlaytestSupport;

/// <summary>
/// The contracts Playtesting consumes: the Commander-legal card stream for the catalog
/// coverage report, the Oracle name lookup for banlist resolution, and the mechanic support
/// contract for the glossary.
/// <see cref="CatalogModule"/> calls it in every runtime mode; registrations stay lazy, so a
/// mode that never resolves them pays nothing.
/// </summary>
internal static class CatalogPlaytestSupportServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogPlaytestSupport(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<ICatalogCommanderLegalCards, CatalogCommanderLegalCards>();
        services.TryAddSingleton<ICatalogOracleNameLookup, CatalogOracleNameLookup>();
        services.TryAddSingleton<ICatalogMechanicSupport, CatalogMechanicSupport>();

        return services;
    }
}
