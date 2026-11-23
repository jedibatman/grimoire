using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests;

/// <summary>
/// The one factory every test that hosts <c>Program</c> goes through. It always sets
/// <c>ConnectionStrings:Platform</c>, to a fixture database or to the unreachable
/// <see cref="UnreachablePlatform"/> address, so no test reaches the checked-in
/// development default, which is a developer's live Compose database.
/// <see cref="GrimoireWebApplicationFactorySuiteTests"/> fails on any other
/// <c>WebApplicationFactory&lt;Program&gt;</c>.
/// </summary>
public sealed class GrimoireWebApplicationFactory : WebApplicationFactory<Program>
{
    /// <summary>A platform address nothing listens on; web starts not-ready.</summary>
    public const string UnreachablePlatform =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1";

    private readonly string _platformConnectionString;
    private readonly IReadOnlyDictionary<string, string?> _settings;
    private readonly Action<IWebHostBuilder>? _configure;

    public GrimoireWebApplicationFactory(
        string platformConnectionString,
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(platformConnectionString);

        _platformConnectionString = platformConnectionString;
        _settings = settings ?? new Dictionary<string, string?>();
        _configure = configure;
    }

    public static GrimoireWebApplicationFactory Unreachable(
        IReadOnlyDictionary<string, string?>? settings = null,
        Action<IWebHostBuilder>? configure = null)
    {
        return new GrimoireWebApplicationFactory(UnreachablePlatform, settings, configure);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Settings go through UseSetting because Program reads the connection strings
        // while it composes services, before app-configuration callbacks apply.
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        _configure?.Invoke(builder);
        builder.UseSetting("ConnectionStrings:Platform", _platformConnectionString);
        if (StartupFilters.Count > 0)
        {
            var filters = StartupFilters.ToArray();
            builder.ConfigureServices(services =>
            {
                foreach (var filter in filters)
                {
                    services.AddSingleton(filter);
                }
            });
        }
    }

    /// <summary>
    /// Startup filters a test registers before the host is first created, for example to
    /// add request middleware or test-only probe endpoints around the real pipeline. They
    /// are added in list order.
    /// </summary>
    public IList<IStartupFilter> StartupFilters { get; } = [];
}
