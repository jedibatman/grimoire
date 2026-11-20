using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Features.Operations.Internal.Worker;

/// <summary>
/// The worker's gated hosted service (design Decision 5): once the readiness gate opens it
/// registers the declared schedules and starts the scheduler; on stop it shuts the scheduler
/// down, interrupting running attempts so Quartz recovers their firings. A transient database
/// error at start is retried after each of <see cref="StartRetryDelays"/>; any other error, or
/// one that outlasts them, still stops the worker.
/// </summary>
internal sealed class OperationsWorkerService(
    OperationsScheduler scheduler,
    ScheduleRegistrar schedules,
    ITargetReadinessGate gate,
    IOperationsFaults faults,
    TimeProvider time,
    ILoggerFactory loggers) : BackgroundService
{
    /// <summary>The waits before each retry of a start that failed on a transient database error.</summary>
    public static readonly TimeSpan[] StartRetryDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)];

    private readonly ILogger _events = loggers.CreateLogger(TargetDiagnosticEvents.JobsCategory);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await gate.WhenOpenAsync(stoppingToken);
        for (var retry = 0; ; retry++)
        {
            try
            {
                await faults.AtAsync(OperationsFaultPoint.BeforeWorkerStart, 0, stoppingToken);
                var quartz = await scheduler.GetAsync(stoppingToken);
                var registered = await schedules.RegisterAsync(quartz, stoppingToken);
                await scheduler.StartAsync(stoppingToken);
                TargetDiagnosticEvents.OperationsWorkerStarted(_events, registered);
                return;
            }
            catch (Exception exception) when (retry < StartRetryDelays.Length
                && !stoppingToken.IsCancellationRequested
                && OperationsTransientErrors.IsTransient(exception))
            {
                var delay = StartRetryDelays[retry];
                TargetDiagnosticEvents.OperationsWorkerStartRetried(_events, retry + 1, delay.TotalMilliseconds);
                await Task.Delay(delay, time, stoppingToken);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await scheduler.ShutdownAsync(cancellationToken);
        }
        finally
        {
            await base.StopAsync(cancellationToken);
        }
    }
}
