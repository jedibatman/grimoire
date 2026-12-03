using Grimoire.Server.Features.Catalog.Internal.Composition;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Catalog.Composition.ProbeSupport;

/// <summary>What each probe registration adds, naming the registration that added it.</summary>
internal sealed record ProbeSupportMarker(string Registration);

// Declared out of order, so the test proves discovery sorts them. The constructors are private,
// as a support area's registration type may keep them.

internal sealed class BetaProbeSupportRegistration : ICatalogSupportRegistration
{
    private BetaProbeSupportRegistration()
    {
    }

    public void AddServices(IServiceCollection services) =>
        services.AddSingleton(new ProbeSupportMarker(nameof(BetaProbeSupportRegistration)));
}

internal sealed class AlphaProbeSupportRegistration : ICatalogSupportRegistration
{
    private AlphaProbeSupportRegistration()
    {
    }

    public void AddServices(IServiceCollection services) =>
        services.AddSingleton(new ProbeSupportMarker(nameof(AlphaProbeSupportRegistration)));
}

/// <summary>Not discovered: discovery creates only concrete, closed types.</summary>
internal abstract class AbstractProbeSupportRegistration : ICatalogSupportRegistration
{
    public abstract void AddServices(IServiceCollection services);
}

/// <summary>Not discovered: an open generic type cannot be created.</summary>
internal sealed class GenericProbeSupportRegistration<T> : ICatalogSupportRegistration
{
    public void AddServices(IServiceCollection services) =>
        services.AddSingleton(new ProbeSupportMarker(typeof(T).Name));
}
