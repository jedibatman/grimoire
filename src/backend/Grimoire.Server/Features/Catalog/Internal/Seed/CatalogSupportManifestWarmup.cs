using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Reading;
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
/// <para>
/// Under the same switch it also starts the keyword browse index's build in the background
/// (speed-up-mechanic-glossary design Decision 5), whatever the manifest's availability, because
/// the index never reads the manifest. It builds only once readiness reports the catalog
/// available, swallows its own failure so the first glossary detail retries, and is cancelled and
/// awaited on stop with any index build in flight.
/// </para>
/// </summary>
internal sealed class CatalogSupportManifestWarmup(
    ICatalogSupportManifest manifest,
    RulesSupportSnapshots snapshots,
    CatalogReadService reads,
    ICatalogReadiness readiness,
    IOptions<RulesSupportOptions> options) : IHostedService, IDisposable
{
    private CancellationTokenSource? _stopping;
    private Task? _warm;
    private bool _disposed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await manifest.EnsureLoadedAsync(cancellationToken);
        if (!options.Value.BuildAtStartup)
        {
            return;
        }

        _stopping = new CancellationTokenSource();
        var token = _stopping.Token;
        var index = Task.Run(() => WarmKeywordIndexAsync(token), CancellationToken.None);
        _warm = manifest.Availability == CatalogSupportManifestAvailability.Available
            ? Task.WhenAll(Task.Run(() => snapshots.WarmAsync(token), CancellationToken.None), index)
            : index;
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
        await reads.KeywordIndex.StopBuildsAsync().WaitAsync(cancellationToken);
        if (_warm is not null)
        {
            await _warm.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Builds the keyword browse index once the catalog is available; never throws.</summary>
    private async Task WarmKeywordIndexAsync(CancellationToken cancellationToken)
    {
        try
        {
            if ((await readiness.GetAsync(cancellationToken)).State == CatalogState.Available)
            {
                await reads.WarmKeywordIndexAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Stopped with the host, or the read or build failed: nothing is remembered, and the
            // first glossary detail builds the index.
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping?.Dispose();
    }
}
