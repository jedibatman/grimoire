using System.Reflection;

namespace Grimoire.Server.Features.Catalog.Internal.Composition;

/// <summary>
/// Finds and applies every <see cref="ICatalogSupportRegistration"/> in an assembly, in ordinal
/// type-name order so registration order is the same on every build.
/// </summary>
internal static class CatalogSupportRegistrations
{
    public static IServiceCollection AddCatalogSupportRegistrations(this IServiceCollection services, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var registration in Discover(assembly))
        {
            registration.AddServices(services);
        }

        return services;
    }

    /// <summary>One instance of each concrete registration type in <paramref name="assembly"/>, by full name.</summary>
    public static ICatalogSupportRegistration[] Discover(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        return assembly
            .GetTypes()
            .Where(static type =>
                type is { IsClass: true, IsAbstract: false, ContainsGenericParameters: false } &&
                typeof(ICatalogSupportRegistration).IsAssignableFrom(type))
            .OrderBy(static type => type.FullName, StringComparer.Ordinal)
            .Select(static type => (ICatalogSupportRegistration)Activator.CreateInstance(
                type,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: null,
                culture: null)!)
            .ToArray();
    }
}
