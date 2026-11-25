using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The analytics persistence registrations: the context on the runtime mode's connection
/// behind the gate-aware read-only interceptor, the <c>migrate</c> step that creates or
/// verifies the three tables, their ownership in the fact check, and the analytics gate.
/// Registering twice changes nothing, so a test host may register it before the feature
/// module does.
/// </summary>
internal static class AnalyticsPersistenceRegistration
{
    public static IServiceCollection AddAnalyticsPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor =>
                descriptor.ServiceType == typeof(IMigrationStep) &&
                descriptor.ImplementationType == typeof(AnalyticsShapeStep)))
        {
            return services;
        }

        services.AddDbContextFactory<AnalyticsDbContext>((serviceProvider, options) =>
        {
            AnalyticsDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<IMigrationStep, AnalyticsShapeStep>();
        foreach (var table in AnalyticsShape.OwnedTables)
        {
            services.AddSingleton(table);
        }

        services.AddSingleton<IAnalyticsStateProbe, AnalyticsStateProbe>();
        return services;
    }
}
