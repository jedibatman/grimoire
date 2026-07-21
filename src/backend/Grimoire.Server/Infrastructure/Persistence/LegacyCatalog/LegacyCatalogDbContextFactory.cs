using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public sealed class LegacyCatalogDbContextFactory(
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
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);

        return new LegacyCatalogDbContext(options.Options);
    }
}
