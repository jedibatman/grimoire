using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// Composes the <c>inspect-legacy-identity</c> one-shot mode. It builds a plain
/// generic host with the target JSON console and the inspection services only: no
/// web host, platform persistence, feature modules, or target options. Nothing in it
/// requires or resolves <c>ConnectionStrings:Platform</c>.
/// </summary>
public static class LegacyIdentityInspectionHost
{
    /// <summary>The process exit code when the live shape differs from the manifest.</summary>
    public const int MismatchExitCode = 2;

    public static async Task<int> RunAsync(string[] args, CancellationToken cancellationToken)
    {
        var builder = CreateBuilder(args);

        // The retired bootstrap-principal setting refuses this mode like every other.
        RetiredTargetConfiguration.ThrowIfPresent(builder.Configuration);

        using var host = builder.Build();
        return await RunAsync(host, cancellationToken);
    }

    internal static HostApplicationBuilder CreateBuilder(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);

        builder.Logging.AddTargetJsonConsole();
        builder.Services.AddSingleton(serviceProvider =>
            LegacyIdentityInspectionConnectionProvider.Create(
                serviceProvider
                    .GetRequiredService<IConfiguration>()
                    .GetConnectionString(
                        PersistenceConfiguration.LegacyIdentityInspectionConnectionName)));
        builder.Services.AddSingleton<LegacyIdentityInspectionRunner>();

        return builder;
    }

    internal static async Task<int> RunAsync(IHost host, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(host);

        var result = await host.Services
            .GetRequiredService<LegacyIdentityInspectionRunner>()
            .RunAsync(cancellationToken);

        return result.Comparison.Matches ? 0 : MismatchExitCode;
    }
}
