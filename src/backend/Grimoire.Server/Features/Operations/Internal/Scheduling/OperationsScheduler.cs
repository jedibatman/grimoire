using System.Collections.Concurrent;
using System.Data.Common;
using Grimoire.Server.Features.Operations.Internal.Jobs;
using Grimoire.Server.Infrastructure.Persistence;
using Quartz;
using Quartz.Extensibility;

namespace Grimoire.Server.Features.Operations.Internal.Scheduling;

/// <summary>
/// Adjusts every scheduler this process builds. Production registers none; the
/// failure-injection suite shortens the clustering check-in and fixes instance ids.
/// </summary>
internal sealed record OperationsSchedulerSettings(
    Action<IQuartzBuilder>? Configure = null,
    Action<ClusteringOptions>? Clustering = null,
    Action<AdoJobStoreOptions>? Store = null)
{
    public static OperationsSchedulerSettings Default { get; } = new();
}

/// <summary>
/// The process's one Quartz.NET scheduler (design Decision 5), built on first use and only
/// after the readiness gate opens. Web and the command modes only ever schedule through it
/// inside enlisted transactions and never start it; the worker's hosted service alone calls
/// <see cref="StartAsync"/>. <c>migrate</c> never resolves it.
/// </summary>
internal sealed class OperationsScheduler(
    TargetPlatformConnection platform,
    ITargetReadinessGate gate,
    TimeProvider time,
    IServiceProvider services,
    JobKindCatalog kinds,
    OperationsSchedulerSettings settings,
    ILoggerFactory loggers) : IAsyncDisposable
{
    private readonly SemaphoreSlim _build = new(1, 1);
    private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private StandaloneSchedulerFactory? _factory;
    private IScheduler? _scheduler;

    /// <summary>Whether this process started its scheduler: only the worker ever does.</summary>
    public bool IsStarted => _started.Task.IsCompleted;

    /// <summary>The scheduler instance id once built, or <c>null</c>.</summary>
    public string? InstanceId => _scheduler?.SchedulerInstanceId;

    /// <summary>Completes once <see cref="StartAsync"/> has started the scheduler.</summary>
    public Task WhenStartedAsync(CancellationToken cancellationToken) => _started.Task.WaitAsync(cancellationToken);

    public async ValueTask<IScheduler> GetAsync(CancellationToken cancellationToken)
    {
        if (_scheduler is { } built)
        {
            return built;
        }

        if (platform.Mode == TargetRuntimeMode.Migrate)
        {
            throw new InvalidOperationException("migrate never resolves the job scheduler.");
        }

        if (!gate.IsOpen)
        {
            throw new InvalidOperationException("The job scheduler is resolved only after the readiness gate opens.");
        }

        await _build.WaitAsync(cancellationToken);
        try
        {
            if (_scheduler is not null)
            {
                return _scheduler;
            }

            var factory = QuartzSchedulerBuilder.Create(quartz =>
            {
                quartz.UseOperationsStore(platform.ConnectionString, settings.Clustering, settings.Store);
                quartz.UseTimeProvider(time);
                quartz.UseJobFactory(new OperationsJobFactory(services));
                quartz.Services.AddSingleton(loggers);
                settings.Configure?.Invoke(quartz);
            }).Build();
            try
            {
                var scheduler = await factory.GetScheduler(cancellationToken);
                await EnsureDurableJobsAsync(scheduler, cancellationToken);
                _factory = factory;
                _scheduler = scheduler;
                return scheduler;
            }
            catch
            {
                await factory.DisposeAsync();
                throw;
            }
        }
        finally
        {
            _build.Release();
        }
    }

    /// <summary>Starts the scheduler. Only the worker calls this.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (platform.Mode != TargetRuntimeMode.Worker)
        {
            throw new InvalidOperationException("Only the worker starts the job scheduler.");
        }

        var scheduler = await GetAsync(cancellationToken);
        await scheduler.Start(cancellationToken);
        _started.TrySetResult();
    }

    /// <summary>
    /// Schedules <paramref name="trigger"/> on <paramref name="transaction"/> as its last
    /// statement. The returned enlistment must be disposed after that transaction ends.
    /// </summary>
    public async Task<IDisposable> ScheduleEnlistedAsync(
        DbTransaction transaction,
        ITrigger trigger,
        TriggerConflict conflict,
        CancellationToken cancellationToken)
    {
        var scheduler = await GetAsync(cancellationToken);
        var enlistment = scheduler.EnlistTransaction(transaction);
        try
        {
            await scheduler.ScheduleTrigger(trigger, conflict, cancellationToken);
            return enlistment;
        }
        catch
        {
            enlistment.Dispose();
            throw;
        }
    }

    /// <summary>Removes <paramref name="key"/> on <paramref name="transaction"/> as its last statement.</summary>
    public async Task<IDisposable> UnscheduleEnlistedAsync(
        DbTransaction transaction,
        TriggerKey key,
        CancellationToken cancellationToken)
    {
        var scheduler = await GetAsync(cancellationToken);
        var enlistment = scheduler.EnlistTransaction(transaction);
        try
        {
            await scheduler.UnscheduleJob(key, cancellationToken);
            return enlistment;
        }
        catch
        {
            enlistment.Dispose();
            throw;
        }
    }

    /// <summary>Stops a started scheduler: running attempts are interrupted, and their firings recovered.</summary>
    public async Task ShutdownAsync(CancellationToken cancellationToken)
    {
        if (_scheduler is { } scheduler && IsStarted && !scheduler.Status.Equals(SchedulerStatus.Shutdown))
        {
            await scheduler.Shutdown(true, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_scheduler is { } scheduler && scheduler.Status != SchedulerStatus.Shutdown)
        {
            await scheduler.Shutdown(IsStarted, CancellationToken.None);
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        _build.Dispose();
    }

    /// <summary>
    /// The durable runner job of every declared queue and the schedule enqueue job. Each is added
    /// only when missing and never replaced, so web and the worker can both build their scheduler
    /// at any time; a job another process added first is kept, and a stored job whose definition
    /// differs from this build's refuses the scheduler rather than being silently overwritten.
    /// </summary>
    private async Task EnsureDurableJobsAsync(IScheduler scheduler, CancellationToken cancellationToken)
    {
        foreach (var queue in kinds.Queues)
        {
            await EnsureDurableJobAsync(
                scheduler,
                JobBuilder.Create<QueuedJobRunner>()
                    .WithIdentity(OperationsJobKeys.Queue(queue))
                    .StoreDurably(true)
                    .RequestRecovery(true)
                    .DisallowConcurrentExecution(true)
                    .Build(),
                cancellationToken);
        }

        await EnsureDurableJobAsync(
            scheduler,
            JobBuilder.Create<ScheduledEnqueueJob>()
                .WithIdentity(OperationsJobKeys.EnqueueJob)
                .StoreDurably(true)
                .Build(),
            cancellationToken);
    }

    private static async Task EnsureDurableJobAsync(IScheduler scheduler, IJobDetail job, CancellationToken cancellationToken)
    {
        if (!await scheduler.Exists(job.Key, cancellationToken))
        {
            try
            {
                await scheduler.AddJob(job, new AddJobOptions { Replace = false }, cancellationToken);
                return;
            }
            catch (ObjectAlreadyExistsException)
            {
                // Another process added it between the check and the add; verify theirs below.
            }
        }

        var stored = await scheduler.GetJobDetail(job.Key, cancellationToken)
            ?? throw new InvalidOperationException($"The durable job {job.Key} disappeared while it was being verified.");
        if (stored.JobType.Type != job.JobType.Type
            || !stored.Durable
            || stored.RequestsRecovery != job.RequestsRecovery
            || stored.ConcurrentExecutionDisallowed != job.ConcurrentExecutionDisallowed)
        {
            throw new InvalidOperationException(
                $"The stored durable job {job.Key} differs from this build's definition; it is not replaced.");
        }
    }
}

/// <summary>
/// Builds each fire's job in its own dependency-injection scope of the application's
/// container, so a runner and the handler it resolves share one scope per attempt.
/// </summary>
internal sealed class OperationsJobFactory(IServiceProvider services) : IJobFactory
{
    public ValueTask<JobScope> CreateJob(TriggerFiredBundle bundle, IScheduler scheduler, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        var scope = services.CreateAsyncScope();
        try
        {
            var job = (IJob)ActivatorUtilities.CreateInstance(scope.ServiceProvider, bundle.JobDetail.JobType.Type);
            return ValueTask.FromResult(new JobScope(job, scope));
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public async ValueTask ReturnJob(JobScope jobScope, CancellationToken cancellationToken)
    {
        if (jobScope.State is AsyncServiceScope scope)
        {
            await scope.DisposeAsync();
        }
    }
}

/// <summary>
/// The fire instances this process is executing right now. The reconciler treats a fired
/// entry of this process's own scheduler as live only while it is listed here.
/// </summary>
internal sealed class ActiveFires
{
    private readonly ConcurrentDictionary<string, long> _fires = new(StringComparer.Ordinal);

    public bool Contains(string fireInstanceId) => _fires.ContainsKey(fireInstanceId);

    public IDisposable Track(string fireInstanceId, long jobId)
    {
        _fires[fireInstanceId] = jobId;
        return new Release(this, fireInstanceId);
    }

    private sealed class Release(ActiveFires owner, string fireInstanceId) : IDisposable
    {
        public void Dispose() => owner._fires.TryRemove(fireInstanceId, out _);
    }
}
