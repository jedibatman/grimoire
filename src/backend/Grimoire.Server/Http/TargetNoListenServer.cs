using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Features;

namespace Grimoire.Server.Http;

/// <summary>
/// The <c>worker</c> mode's server: it binds no address and serves no request, so the worker
/// host runs only its hosted services, with the same lifetime and shutdown as the web host.
/// </summary>
internal sealed class TargetNoListenServer : IServer
{
    public IFeatureCollection Features { get; } = new FeatureCollection();

    public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
        where TContext : notnull => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
    }
}
