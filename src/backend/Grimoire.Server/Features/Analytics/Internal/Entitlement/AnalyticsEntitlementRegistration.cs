using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Analytics.Internal.Entitlement;

/// <summary>
/// The product-access service behind the console routes and the <c>grant-analytics</c>
/// command, registered in every mode, with the command published to the composition root as
/// <see cref="GrantAnalyticsModeCommand"/>. Both reach accounts only through the Accounts
/// contracts, so neither needs the analytics shape.
/// </summary>
internal static class AnalyticsEntitlementRegistration
{
    public static IServiceCollection AddAnalyticsEntitlement(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ProductAccessService>();
        services.AddSingleton<GrantAnalyticsCommand>();
        services.AddSingleton<GrantAnalyticsModeCommand>(static provider =>
            provider.GetRequiredService<GrantAnalyticsCommand>().RunAsync);
        return services;
    }
}
