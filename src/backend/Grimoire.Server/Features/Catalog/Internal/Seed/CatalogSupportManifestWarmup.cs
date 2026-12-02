using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// Loads the support manifest while the web host starts. The host completes every hosted
/// service's start before it serves a request, so no request path performs the read. It is
/// registered in the <c>web</c> mode only: the worker never reads the manifest, and the one
/// command mode that does, <c>playtest-coverage</c>, loads it in <c>Program</c>.
/// <para>
/// Once the manifest is available, and unless <c>Catalog:RulesSupport:BuildAtStartup</c> is off,
/// it starts the format snapshot's build in the background without awaiting it (design
/// Decision 5): the background task, not the start, checks readiness and reads the latest
/// completed import, so no database read delays startup. Stopping cancels that task and any
/// build in flight, whether the startup build or one a request started, and awaits both; a
/// build cancelled at shutdown is not a failure.
/// </para>
/// </summary>
internal sealed class CatalogSupportManifestWarmup(
    ICatalogSupportManifest manifest,
    RulesSupportSnapshots snapshots,
    IOptions<RulesSupportOptions> options) : IHostedService, IDisposable
{
    private CancellationTokenSource? _stopping;
    private Task? _warm;
    private bool _disposed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await manifest.EnsureLoadedAsync(cancellationToken);
        if (manifest.Availability != CatalogSupportManifestAvailability.Available || !options.Value.BuildAtStartup)
        {
            return;
        }

        _stopping = new CancellationTokenSource();
        var token = _stopping.Token;
        _warm = Task.Run(() => snapshots.WarmAsync(token), CancellationToken.None);
    }

    /// <remarks>A host may stop again after it has been disposed; that second stop finds nothing running.</remarks>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Every build in flight is cancelled and awaited, the startup build or one a request
        // started, so the provider is never disposed under a running build.
        if (_stopping is not null && !_disposed)
        {
            await _stopping.CancelAsync();
        }

        await snapshots.StopBuildsAsync().WaitAsync(cancellationToken);
        if (_warm is not null)
        {
            await _warm.WaitAsync(cancellationToken);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping?.Dispose();
    }
}
