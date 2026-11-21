using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// The <c>catalog-seed-refresh</c> host command: no web host, no database, and no
/// <c>ConnectionStrings:Platform</c>. It reads only the <c>Catalog</c> configuration
/// (environment variables and app settings), fetches Scryfall, and writes the bundle.
/// Exit codes: <c>0</c> written, <c>1</c> failed, <c>2</c> invalid arguments. The composition
/// root reaches it through <see cref="FeatureHostCommands"/>.
/// </summary>
internal sealed class CatalogSeedRefreshHost : IFeatureHostCommand
{
    public TargetRuntimeMode Mode => TargetRuntimeMode.CatalogSeedRefresh;

    Task<int> IFeatureHostCommand.RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        RunAsync(arguments, cancellationToken);

    public static async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (!CatalogSeedRefreshArguments.TryParse(arguments, out var parsed, out var error))
        {
            await Console.Error.WriteLineAsync(error.AsMemory(), CancellationToken.None);
            return 2;
        }

        using var host = CreateBuilder().Build();
        try
        {
            await host.Services.GetRequiredService<CatalogSeedRefreshCommand>().RunAsync(parsed!, cancellationToken);
            return 0;
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // The command has already logged the failure by exception type.
            await Console.Error.WriteLineAsync($"catalog-seed-refresh failed: {exception.GetType().Name}".AsMemory(), CancellationToken.None);
            return 1;
        }
    }

    /// <summary>
    /// The host builder: the <c>Catalog</c> configuration and only the database-free seed
    /// refresh services, so it builds under <c>Development</c>'s <c>ValidateOnBuild</c>.
    /// <paramref name="environmentName"/> overrides the environment, for tests.
    /// </summary>
    internal static HostApplicationBuilder CreateBuilder(string? environmentName = null)
    {
        // The command's own arguments never become configuration values.
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], EnvironmentName = environmentName });
        builder.Logging.ClearProviders();
        builder.Logging.AddTargetJsonConsole();
        builder.Services.AddCatalogSeedRefresh();
        return builder;
    }

    /// <summary>
    /// The embedded symbology copy beside the server source: under
    /// <paramref name="contentRootPath"/> when that is the server project, as under
    /// <c>dotnet run</c>, or found by walking up to the repository's server project.
    /// </summary>
    public static string ResolveSymbologyCopyPath(string contentRootPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(contentRootPath);

        var direct = Path.Combine(contentRootPath, CatalogSeedRefreshCommand.SymbologyCopyRelativePath);
        if (Directory.Exists(Path.GetDirectoryName(direct)))
        {
            return direct;
        }

        var projectRelative = Path.Combine("src", "backend", "Grimoire.Server", CatalogSeedRefreshCommand.SymbologyCopyRelativePath);
        for (var directory = new DirectoryInfo(contentRootPath); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, projectRelative);
            if (Directory.Exists(Path.GetDirectoryName(candidate)))
            {
                return candidate;
            }
        }

        return direct;
    }
}
