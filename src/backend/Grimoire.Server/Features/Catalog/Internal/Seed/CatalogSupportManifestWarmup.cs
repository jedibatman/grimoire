using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Seed;

/// <summary>
/// Loads the support manifest while the web host starts. The host completes every hosted
/// service's start before it serves a request, so no request path performs the read. It is
/// registered in the <c>web</c> mode only: the worker never reads the manifest, and the one
/// command mode that does, <c>playtest-coverage</c>, loads it in <c>Program</c>.
/// </summary>
internal sealed class CatalogSupportManifestWarmup(ICatalogSupportManifest manifest) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => manifest.EnsureLoadedAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
