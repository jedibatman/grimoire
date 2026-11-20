namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// The runtime mode <see cref="PersistenceServiceCollectionExtensions.AddTargetPersistence"/>
/// composed the services for, and whether the run is build-time OpenAPI generation. Feature
/// modules read it while they register, so each registers only the background work its mode
/// runs: the <c>worker</c> mode runs the Operations worker and no web hosted service, and no
/// mode registers database-touching hosted work during document generation.
/// </summary>
public sealed record TargetRuntimeModeRegistration(TargetRuntimeMode Mode, bool DocumentGeneration)
{
    /// <summary>
    /// The registration on <paramref name="services"/>, or <c>null</c> when target persistence
    /// was not registered (a test host that composes feature modules alone).
    /// </summary>
    public static TargetRuntimeModeRegistration? Find(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        return services
            .LastOrDefault(static descriptor => descriptor.ServiceType == typeof(TargetRuntimeModeRegistration))
            ?.ImplementationInstance as TargetRuntimeModeRegistration;
    }
}
