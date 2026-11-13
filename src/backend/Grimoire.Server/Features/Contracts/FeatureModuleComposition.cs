using System.Reflection;

namespace Grimoire.Server.Features.Contracts;

/// <summary>
/// Composes every <see cref="IFeatureModule"/> in the server assembly in ordinal
/// type-name order, so registration and endpoint order are deterministic.
/// </summary>
public static class FeatureModuleComposition
{
    public static IServiceCollection AddFeatureModules(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        foreach (var module in DiscoverModules())
        {
            module.AddServices(services);
        }

        return services;
    }

    public static IEndpointRouteBuilder MapFeatureModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        // The same discovered set as AddFeatureModules; DI registrations cannot add endpoints.
        foreach (var module in DiscoverModules())
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }

    private static IFeatureModule[] DiscoverModules()
    {
        return typeof(IFeatureModule)
            .Assembly
            .GetTypes()
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                typeof(IFeatureModule).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .Select(static type => (IFeatureModule)Activator.CreateInstance(
                type,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: null,
                culture: null)!)
            .ToArray();
    }
}
