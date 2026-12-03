namespace Grimoire.Server.Features.Catalog.Internal.Composition;

/// <summary>
/// Registers the services of one Catalog consumer-support area
/// (<c>Features/Catalog/Internal/&lt;Consumer&gt;Support</c>). <see cref="CatalogModule"/> discovers
/// every implementation in the server assembly, so a new consumer adds no line to it and Catalog
/// keeps its one <see cref="Grimoire.Server.Features.Contracts.IFeatureModule"/>.
/// </summary>
internal interface ICatalogSupportRegistration
{
    void AddServices(IServiceCollection services);
}
