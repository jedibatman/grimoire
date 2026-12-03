using Grimoire.Server.Features.Catalog.Internal;
using Grimoire.Server.Features.Catalog.Internal.Composition;
using Grimoire.Server.IntegrationTests.Catalog.Composition.ProbeSupport;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Catalog.Composition;

/// <summary>
/// Proves the Catalog support registration hook with probe registrations in this assembly: a
/// <c>&lt;Consumer&gt;Support</c> area's registration type is found and applied without any line
/// in <see cref="CatalogModule"/>.
/// </summary>
public sealed class CatalogSupportRegistrationTests
{
    [Fact]
    public void EveryRegistrationIsAppliedInOrdinalTypeNameOrder()
    {
        var services = new ServiceCollection();

        services.AddCatalogSupportRegistrations(typeof(CatalogSupportRegistrationTests).Assembly);

        var areas = services
            .Where(static descriptor => descriptor.ServiceType == typeof(ProbeSupportMarker))
            .Select(static descriptor => ((ProbeSupportMarker)descriptor.ImplementationInstance!).Registration)
            .ToArray();
        Assert.Equal([nameof(AlphaProbeSupportRegistration), nameof(BetaProbeSupportRegistration)], areas);
    }

    [Fact]
    public void DiscoverySkipsAbstractAndOpenGenericTypes()
    {
        var found = CatalogSupportRegistrations
            .Discover(typeof(CatalogSupportRegistrationTests).Assembly)
            .Select(static registration => registration.GetType().Name)
            .ToArray();

        Assert.Equal([nameof(AlphaProbeSupportRegistration), nameof(BetaProbeSupportRegistration)], found);
    }

    [Fact]
    public void CatalogModuleAppliesTheServerAssemblysRegistrations()
    {
        // Every registration the server declares can be created and applied; CatalogModule runs
        // the same discovery over the same assembly, so composing it applies them all.
        var services = new ServiceCollection();
        var expected = CatalogSupportRegistrations.Discover(typeof(CatalogModule).Assembly);
        foreach (var registration in expected)
        {
            registration.AddServices(services);
        }

        var composed = new ServiceCollection();
        new CatalogModule().AddServices(composed);

        Assert.All(services, descriptor => Assert.Contains(
            composed,
            candidate => candidate.ServiceType == descriptor.ServiceType &&
                         candidate.ImplementationType == descriptor.ImplementationType));
    }
}
