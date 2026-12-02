using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// Builds the production persistence and feature registrations for one runtime mode
/// without a web host, so a test can run <c>migrate</c>, a guarded one-shot mode, or a
/// readiness pass exactly as that mode binds them.
/// </summary>
internal static class ServerServices
{
    public static ServiceProvider Create(
        RuntimeMode mode,
        IReadOnlyDictionary<string, string?> settings,
        TestLogCollectorProvider? logs = null,
        TimeProvider? timeProvider = null,
        Action<IServiceCollection>? configure = null,
        Action<IServiceCollection>? afterProduction = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        if (timeProvider is not null)
        {
            // Registered first, so the production TryAdd of TimeProvider.System yields.
            services.AddSingleton(timeProvider);
        }

        if (logs is null)
        {
            services.AddLogging();
        }
        else
        {
            services.AddLogging(logging => logging.AddProvider(logs));
        }

        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostApplicationLifetime, ApplicationLifetime>();

        // The walk fixture support manifest, constructed loaded, so no test service provider
        // reads the committed seed manifest; a test's own registration below replaces it.
        services.AddSingleton<ICatalogSupportManifest>(TestSupportManifests.WalkFixture());

        // Before the production registrations, so a test's seams win their TryAdd.
        configure?.Invoke(services);
        services.AddPersistence(configuration, mode);
        services.AddFeatureModules();

        // After the production registrations, so a test can take one of them back out.
        afterProduction?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    /// <summary>
    /// Runs a full <c>migrate</c> with <paramref name="settings"/>. Before a restamp it
    /// closes every idle pooled connection in the process: production runs the restamp as
    /// a one-shot process, and its no-other-sessions check would otherwise count
    /// the test's own idle sessions. Other collections' busy connections are unaffected.
    /// </summary>
    public static async Task MigrateAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken,
        MigrationArguments? arguments = null,
        TestLogCollectorProvider? logs = null)
    {
        if (arguments?.RestampDatabaseMarker is not null)
        {
            NpgsqlConnection.ClearAllPools();
        }

        await using var services = Create(RuntimeMode.Migrate, settings, logs);
        await services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(arguments ?? MigrationArguments.None, cancellationToken);
    }

    /// <summary>
    /// Builds a provider for the guarded web-role one-shot mode (<c>promote-admin</c>)
    /// and runs its one-shot guard, which opens that provider's write gate, so a test
    /// can use the catalog and Accounts services as the web role behind the guard.
    /// </summary>
    public static async Task<ServiceProvider> CreateGuardedAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null,
        TimeProvider? timeProvider = null,
        Action<IServiceCollection>? afterProduction = null)
    {
        var services = Create(RuntimeMode.PromoteAdmin, settings, logs, timeProvider, afterProduction: afterProduction);
        try
        {
            await services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken);
            return services;
        }
        catch
        {
            await services.DisposeAsync();
            throw;
        }
    }
}
