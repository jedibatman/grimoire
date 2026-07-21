using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public static class PlatformDbContextOptions
{
    public static void Configure(DbContextOptionsBuilder options, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        options.UseNpgsql(
            connectionString,
            npgsql => npgsql.MigrationsHistoryTable(
                PlatformDbContext.MigrationsHistoryTableName,
                PlatformDbContext.SchemaName));
        options.EnableDetailedErrors(false);
        options.EnableSensitiveDataLogging(false);
    }
}
