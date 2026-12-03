using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// Registers the playtesting persistence: the context, the availability probe, the ruleset
/// reader, and the rules shape and rules text shape steps, each with its owned tables, its one
/// grant list, and its facts.
/// </summary>
internal static class PlaytestPersistenceRegistration
{
    /// <summary>
    /// The context on the runtime mode's connection behind the gate-aware read-only
    /// interceptor, the availability probe, the ruleset reader, and the rules shape and rules
    /// text shape steps.
    /// Registering twice changes nothing.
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
        services.AddRulesShapeStep();
        return services;
    }

    /// <summary>
    /// The <c>migrate</c> step that creates or verifies the two ruleset tables, with its one
    /// grant list and facts, and the two tables' ownership in the fact check. It runs at
    /// <see cref="MigrationStepOrder.RulesShape"/>, after the deck step creates the banlist
    /// tables the grant list names. The rules text shape step at
    /// <see cref="MigrationStepOrder.RulesTextShape"/> and its owned table are registered with
    /// it and only with it, because that table's foreign key needs <c>mtg_rulesets</c>.
    /// Registering twice changes nothing.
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

        services.AddSingleton<IMigrationStep, RulesTextShapeStep>();
        foreach (var table in RulesTextShape.OwnedTables)
        {
            services.AddSingleton(table);
        }

        return services;
    }
}
