namespace Grimoire.Server.Infrastructure.Diagnostics;

internal sealed class TargetLifecycleLogger(ILogger<TargetLifecycleLogger> logger) : IHostedService
{
    private const string LifecycleTraceId = "lifecycle";
    private const string LifecycleRoute = "lifecycle";

    public Task StartAsync(CancellationToken cancellationToken)
    {
        TargetDiagnosticEvents.TargetStarted(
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
        TargetDiagnosticEvents.TargetStopping(
            logger,
            LifecycleTraceId,
            LifecycleRoute,
            "stopping",
            0,
            null);

        return Task.CompletedTask;
    }
}
