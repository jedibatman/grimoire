using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// Registers the playtesting persistence: the context, the availability probe, and the
/// ruleset reader. The rules shape step, its owned tables, and its grants are registered
/// only once the banlist tables they grant on exist (task 3.7).
/// </summary>
internal static class PlaytestPersistenceRegistration
{
    /// <summary>
    /// The context on the runtime mode's connection behind the gate-aware read-only
    /// interceptor, the availability probe, and the ruleset reader. Registering twice changes
    /// nothing.
    /// </summary>
    public static IServiceCollection AddPlaytestPersistence(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor => descriptor.ServiceType == typeof(IPlaytestRulesetReader)))
        {
            return services;
        }

        services.AddDbContextFactory<PlaytestingDbContext>((serviceProvider, options) =>
        {
            PlaytestingDbContextOptions.Configure(
                options,
                serviceProvider.GetRequiredService<PlatformConnection>().ConnectionString);
            options.AddInterceptors(serviceProvider.GetRequiredService<ReadOnlyCommandInterceptor>());
        });
        services.AddSingleton<IPlaytestingAvailabilityProbe, PlaytestingAvailabilityProbe>();
        services.AddSingleton<IPlaytestRulesetReader, PlaytestRulesetReader>();
        return services;
    }

    /// <summary>
    /// The <c>migrate</c> step that creates or verifies the two ruleset tables, with its one
    /// grant list and facts, and the two tables' ownership in the fact check. Registering
    /// twice changes nothing. Production calls it from <see cref="AddPlaytestPersistence"/>
    /// once the deck shape creates the banlist tables the grant list names; test hosts call it
    /// themselves.
    /// </summary>
    public static IServiceCollection AddRulesShapeStep(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (services.Any(static descriptor =>
                descriptor.ServiceType == typeof(IMigrationStep) &&
                descriptor.ImplementationType == typeof(RulesShapeStep)))
        {
            return services;
        }

        services.AddSingleton<IMigrationStep, RulesShapeStep>();
        foreach (var table in RulesShape.OwnedTables)
        {
            services.AddSingleton(table);
        }

        return services;
    }
}
