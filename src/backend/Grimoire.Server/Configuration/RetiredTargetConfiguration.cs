using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

namespace Grimoire.Server.Configuration;

/// <summary>
/// Refuses configuration for removed features, so a stale setting fails startup loudly
/// instead of being silently ignored. The bootstrap principal was removed when real
/// browser sessions arrived; any <c>Target:BootstrapPrincipal</c> key, from any
/// configuration source, in any environment and runtime mode, now stops the process
/// with the <c>target_configuration_invalid</c> reason.
/// </summary>
internal static class RetiredTargetConfiguration
{
    public const string BootstrapPrincipalSection = "Target:BootstrapPrincipal";

    public const string BootstrapPrincipalRemoved =
        "Target:BootstrapPrincipal was removed; sign in through the account pages instead. Remove every Target:BootstrapPrincipal setting.";

    public static void ThrowIfPresent(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (configuration.GetSection(BootstrapPrincipalSection).Exists())
        {
            throw new TargetUsageException(BootstrapPrincipalRemoved);
        }
    }
}
