using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed class PlatformMigrationRunner(
    IConfiguration configuration,
    ILogger<PlatformMigrationRunner> logger) : IPlatformMigrationRunner
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextOptions.Configure(
            options,
            PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(configuration));

        await using var context = new PlatformDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);

        TargetDiagnosticEvents.PlatformMigrationCompleted(logger);
    }
}
