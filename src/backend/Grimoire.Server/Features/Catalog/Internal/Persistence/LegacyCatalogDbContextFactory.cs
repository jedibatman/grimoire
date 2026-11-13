using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Creates the read-only legacy catalog context: the read-only data source, no
/// tracking, and the <see cref="ReadOnlyCommandInterceptor"/> that refuses every
/// non-read command before it reaches the server.
/// </summary>
internal sealed class LegacyCatalogDbContextFactory(
    ILegacyCatalogConnectionProvider connectionProvider) :
    IDbContextFactory<LegacyCatalogDbContext>
{
    public LegacyCatalogDbContext CreateDbContext()
    {
        return Create();
    }

    public Task<LegacyCatalogDbContext> CreateDbContextAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Create());
    }

    private LegacyCatalogDbContext Create()
    {
        var options = new DbContextOptionsBuilder<LegacyCatalogDbContext>();
        options.UseNpgsql(connectionProvider.GetRequiredDataSource());
        options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        options.AddInterceptors(ReadOnlyCommandInterceptor.Instance);
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);

        return new LegacyCatalogDbContext(options.Options);
    }
}
