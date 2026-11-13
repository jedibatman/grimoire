namespace Grimoire.Server.Features.Contracts;

/// <summary>
/// The public composition contract each feature implements once, beneath its own
/// <c>Internal</c> namespace. The composition root reaches feature services and
/// endpoints only through this interface, so feature implementation types stay
/// internal and unreferenced outside the feature.
/// </summary>
public interface IFeatureModule
{
    void AddServices(IServiceCollection services);

    void MapEndpoints(IEndpointRouteBuilder endpoints);
}
