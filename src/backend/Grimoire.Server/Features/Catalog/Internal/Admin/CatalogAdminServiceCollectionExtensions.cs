using Grimoire.Server.Features.Catalog.Contracts;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

/// <summary>
/// Lane T's composition (migrate-catalog-ingestion-operations task 5.1): the administrator
/// operations shared by both transports and the <c>catalog-sync</c> and <c>jobs</c> commands.
/// <see cref="CatalogModule"/> calls it in every runtime mode; registrations stay lazy, so a
/// mode that never resolves them pays nothing. The summaries, console read model, and Operations
/// contracts come from <c>AddCatalogRecurringWork()</c> and the Operations feature.
/// </summary>
internal static class CatalogAdminServiceCollectionExtensions
{
    public static IServiceCollection AddCatalogAdmin(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<CatalogAdminOperations>();
        services.TryAddSingleton<ICatalogSyncCommand, CatalogSyncCommand>();
        services.TryAddSingleton<ICatalogJobsCommand, CatalogJobsCommand>();

        return services;
    }
}
