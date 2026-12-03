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
    public void CatalogModuleAppliesTheServerRegistrationsLastWithoutShadowingItsOwn()
    {
        // The server's support registrations, applied alone.
        var support = new ServiceCollection();
        foreach (var registration in CatalogSupportRegistrations.Discover(typeof(CatalogModule).Assembly))
        {
            registration.AddServices(support);
        }

        var composed = new ServiceCollection();
        new CatalogModule().AddServices(composed);

        // CatalogModule applies them last, all of them (a TryAdd skipped for an existing service
        // would shorten the tail), and none registers a service the module itself registers, so
        // a support area can neither replace nor hide another consumer's implementation.
        Assert.True(composed.Count >= support.Count);
        var tail = composed.Skip(composed.Count - support.Count).Select(static descriptor => descriptor.ServiceType);
        Assert.Equal(support.Select(static descriptor => descriptor.ServiceType), tail);
        var own = composed.Take(composed.Count - support.Count).Select(static descriptor => descriptor.ServiceType).ToHashSet();
        Assert.Empty(support.Select(static descriptor => descriptor.ServiceType).Where(own.Contains).Select(static type => type.FullName));
    }
}
