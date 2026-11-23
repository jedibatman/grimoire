namespace Grimoire.Server.Infrastructure.Diagnostics;

internal sealed class LifecycleLogger(ILogger<LifecycleLogger> logger) : IHostedService
{
    private const string LifecycleTraceId = "lifecycle";
    private const string LifecycleRoute = "lifecycle";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        DiagnosticEvents.Started(
            logger,
            LifecycleTraceId,
            LifecycleRoute,
            "started",
            0,
            null);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        DiagnosticEvents.Stopping(
            logger,
            LifecycleTraceId,
            LifecycleRoute,
            "stopping",
            0,
            null);

        return Task.CompletedTask;
    }
}
