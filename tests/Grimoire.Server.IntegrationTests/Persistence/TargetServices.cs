using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// Builds the production persistence and feature registrations for one runtime mode
/// without a web host, so a test can run <c>migrate</c>, the catalog inspection, or a
/// readiness pass exactly as that mode binds them.
/// </summary>
internal static class TargetServices
{
    public static ServiceProvider Create(
        TargetRuntimeMode mode,
        IReadOnlyDictionary<string, string?> settings,
        TestLogCollectorProvider? logs = null,
        TimeProvider? timeProvider = null)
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
        services.AddTargetPersistence(configuration, mode);
        services.AddFeatureModules();
        return services.BuildServiceProvider(validateScopes: true);
    }

    /// <summary>Runs a full <c>migrate</c> with <paramref name="settings"/>.</summary>
    public static async Task MigrateAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken,
        TargetMigrationArguments? arguments = null,
        TestLogCollectorProvider? logs = null)
    {
        await using var services = Create(TargetRuntimeMode.Migrate, settings, logs);
        await services
            .GetRequiredService<IPlatformMigrationRunner>()
            .RunAsync(arguments ?? TargetMigrationArguments.None, cancellationToken);
    }

    /// <summary>
    /// Builds a catalog <c>inspect-legacy</c> provider and runs its one-shot guard, which
    /// opens that provider's write gate.
    /// </summary>
    public static async Task<ServiceProvider> CreateGuardedInspectionAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null)
    {
        var services = Create(TargetRuntimeMode.InspectLegacy, settings, logs);
        try
        {
            await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
            return services;
        }
        catch
        {
            await services.DisposeAsync();
            throw;
        }
    }
}
