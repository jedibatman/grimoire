using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests;

/// <summary>
/// The one factory every test that hosts <c>Program</c> goes through. It always sets
/// <c>ConnectionStrings:Platform</c>, to a fixture database or to the unreachable
/// <see cref="UnreachablePlatform"/> address, so no test reaches the checked-in
/// development default, which is a developer's live Compose database.
/// <see cref="GrimoireWebApplicationFactorySuiteTests"/> fails on any other
/// <c>WebApplicationFactory&lt;Program&gt;</c>. It also registers the walk fixture support
/// manifest, constructed loaded, so a host never parses the committed seed manifest unless a
/// test sets <see cref="ReadsSeedSupportManifest"/>, and turns the rules support snapshot's
/// startup build off.
/// </summary>
public sealed class GrimoireWebApplicationFactory : WebApplicationFactory<Program>
{
    /// <summary>A platform address nothing listens on; web starts not-ready.</summary>
    public const string UnreachablePlatform =
        "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1";

    /// <summary>The setting that starts the rules support snapshot build with the web host; off here unless a test's settings turn it on.</summary>
    public const string RulesSupportBuildAtStartupSetting = "Catalog:RulesSupport:BuildAtStartup";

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
        // Integration hosts build the rules support snapshot only on demand, so a startup build
        // never reads a fixture database behind a test's back; a test's own settings may turn
        // it back on.
        builder.UseSetting(RulesSupportBuildAtStartupSetting, "false");

        // Settings go through UseSetting because Program reads the connection strings
        // while it composes services, before app-configuration callbacks apply.
        foreach (var (key, value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        if (!ReadsSeedSupportManifest)
        {
            // Before the test's own configuration, so a test's ConfigureTestServices can replace it.
            builder.ConfigureTestServices(static services =>
                services.AddSingleton<ICatalogSupportManifest>(TestSupportManifests.WalkFixture()));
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

    /// <summary>
    /// When set before the host is first created, the host keeps the production loader, which
    /// reads the committed seed manifest as the web host starts.
    /// </summary>
    public bool ReadsSeedSupportManifest { get; set; }
}
