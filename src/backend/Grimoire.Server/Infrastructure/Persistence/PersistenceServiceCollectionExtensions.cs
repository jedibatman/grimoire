using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Grimoire.Server.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the generic persistence adapters for <paramref name="mode"/>: the
    /// database connection the platform context, feature contexts, and Data
    /// Protection key ring bind to, the readiness gate and its gate-aware interceptor,
    /// the database guard, the migration runner, and readiness. Feature-owned
    /// mappings, steps, and checks register in their feature modules.
    /// </summary>
    /// <remarks>
    /// <c>migrate</c> binds to <c>ConnectionStrings:PlatformMigrations</c>, the
    /// migration role, and resolves it only when the run starts, so the runner reports
    /// a missing migration connection before a missing web role. Every other mode binds
    /// to <c>ConnectionStrings:Platform</c>, the web role, and requires it here.
    /// With <paramref name="documentGeneration"/> (build-time OpenAPI generation), no
    /// hosted service and no key-ring access reaches a database: the readiness monitor
    /// is not hosted and the Data Protection key ring stays in memory.
    /// </remarks>
    public static IServiceCollection AddPersistence(
        this IServiceCollection services,
        IConfiguration configuration,
        RuntimeMode mode,
        bool documentGeneration = false)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (mode == RuntimeMode.Migrate)
        {
            services.AddSingleton(_ => new PlatformConnection(
                mode,
                PersistenceConfiguration.PlatformMigrationsConnectionName,
                PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(configuration)));
        }
        else
        {
            var connectionString = PersistenceConfiguration.GetRequiredPlatformConnectionString(configuration);
            if (DatabaseGuardModes.PolicyFor(mode) == GuardPolicy.MarkedReader)
            {
                connectionString = ReadOnlySessions(connectionString);
            }

            var platformConnection = new PlatformConnection(
                mode,
                PersistenceConfiguration.PlatformConnectionName,
                connectionString);
            services.AddSingleton(platformConnection);
        }

        services.AddSingleton<ReadinessGate>();
        services.AddSingleton<IReadinessGate>(serviceProvider =>
            serviceProvider.GetRequiredService<ReadinessGate>());
        services.AddSingleton(serviceProvider => ReadOnlyCommandInterceptor.ForGate(
            serviceProvider.GetRequiredService<IReadinessGate>()));

        services.AddDbContextFactory<PlatformDbContext>((serviceProvider, options) =>
        {
            PlatformDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddPlatformDataProtection(documentGeneration);

        services.AddSingleton(new RuntimeModeRegistration(mode, documentGeneration));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<OneShotGuard>();
        services.AddSingleton<IPlatformMigrationRunner, PlatformMigrationRunner>();
        services.AddSingleton<ReadinessMonitor>();
        services.AddSingleton<IPlatformReadinessProbe, PlatformReadinessProbe>();

        if (mode is RuntimeMode.Web or RuntimeMode.Worker && !documentGeneration)
        {
            // The first readiness pass runs at host start: a refused database fails
            // startup; an unreachable or pending one starts not-ready and keeps polling.
            // The worker runs the same monitor, because its gate opens the same way.
            services.AddHostedService(serviceProvider =>
                serviceProvider.GetRequiredService<ReadinessMonitor>());
        }

        return services;
    }

    /// <summary>
    /// The connection string with every transaction read-only by default: PostgreSQL then
    /// refuses a write of a read-only mode unless code explicitly opens a read-write
    /// transaction, which no feature does.
    /// </summary>
    internal static string ReadOnlySessions(string connectionString)
    {
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(connectionString);
        const string ReadOnly = "-c default_transaction_read_only=on";
        builder.Options = string.IsNullOrWhiteSpace(builder.Options) ? ReadOnly : $"{builder.Options} {ReadOnly}";
        return builder.ConnectionString;
    }
}
