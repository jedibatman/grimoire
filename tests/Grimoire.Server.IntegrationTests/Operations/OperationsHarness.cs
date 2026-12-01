using System.Data;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Features.Operations.Internal.Scheduling;
using Grimoire.Server.Features.Operations.Internal.Worker;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Quartz;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The in-process operations harness: a migrated database with the suite's tables,
/// one shared clock (a <see cref="FakeTimeProvider"/>, or real time for case 21), one shared
/// handler script, and any number of nodes. A worker node is the production <c>worker</c>
/// registration with its hosted services started by hand; a web node is the production
/// <c>web</c> registration, whose scheduler is built on first enqueue and never started.
/// </summary>
internal sealed class OperationsHarness : IAsyncDisposable
{
    /// <summary>The real-time ceiling for any one wait, so a broken case fails rather than hangs.</summary>
    public static readonly TimeSpan RealTimeLimit = TimeSpan.FromSeconds(90);

    private readonly List<OperationsNode> _nodes = [];

    private OperationsHarness(PostgreSqlFixture fixture, TimeProvider time, ITestOutputHelper output)
    {
        Fixture = fixture;
        Time = time;
        Output = output;
    }

    public PostgreSqlFixture Fixture { get; }

    public TimeProvider Time { get; }

    /// <summary>The fake clock, or <c>null</c> when the harness runs on real time.</summary>
    public FakeTimeProvider? Clock => Time as FakeTimeProvider;

    public ITestOutputHelper Output { get; }

    public TestJobScript Script { get; } = new();

    public TestLogCollectorProvider Logs { get; } = new();

    /// <summary>Extra registrations every node gets, such as a test schedule.</summary>
    public Action<IServiceCollection>? ConfigureNodes { get; set; }

    public static async Task<OperationsHarness> CreateAsync(
        PostgreSqlFixture fixture,
        ITestOutputHelper output,
        CancellationToken cancellationToken,
        DateTimeOffset? start = null,
        bool realTime = false,
        bool migrate = true)
    {
        await fixture.ResetAsync(cancellationToken);
        if (migrate)
        {
            await fixture.MigrateAsync(cancellationToken);
            await OperationsTestDatabase.CreateAsync(fixture, cancellationToken);
        }

        TimeProvider time = realTime
            ? TimeProvider.System
            : new FakeTimeProvider(start ?? DefaultStart());
        return new OperationsHarness(fixture, time, output);
    }

    /// <summary>
    /// Runs <c>migrate</c> and creates the suite's tables, for a harness created with
    /// <c>migrate: false</c> whose nodes started on the empty database.
    /// </summary>
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await Fixture.MigrateAsync(cancellationToken);
        await OperationsTestDatabase.CreateAsync(Fixture, cancellationToken);
    }

    /// <summary>
    /// Noon UTC today: far from the production schedules every node registers (the daily
    /// Catalog ones at 00:00 and pruning at 00:30 UTC), so a test that pumps the fake clock
    /// for minutes or hours never fires one, whatever the wall clock reads.
    /// </summary>
    private static DateTimeOffset DefaultStart() =>
        new(DateTimeOffset.UtcNow.UtcDateTime.Date.AddHours(12), TimeSpan.Zero);

    /// <summary>
    /// Starts a worker node. <paramref name="configureFaults"/> runs before its hosted services
    /// start; with <paramref name="waitForStart"/> false the call returns without waiting for
    /// its scheduler to start. With <paramref name="requireOpen"/> false the node may start
    /// while its readiness gate is still closed.
    /// </summary>
    public Task<OperationsNode> StartWorkerAsync(
        string instanceId,
        CancellationToken cancellationToken,
        Action<TestOperationsFaults>? configureFaults = null,
        bool waitForStart = true,
        bool requireOpen = true) =>
        StartNodeAsync(RuntimeMode.Worker, instanceId, cancellationToken, configureFaults, waitForStart, requireOpen);

    public Task<OperationsNode> StartWebAsync(string instanceId, CancellationToken cancellationToken) =>
        StartNodeAsync(RuntimeMode.Web, instanceId, cancellationToken);

    private async Task<OperationsNode> StartNodeAsync(
        RuntimeMode mode,
        string instanceId,
        CancellationToken cancellationToken,
        Action<TestOperationsFaults>? configureFaults = null,
        bool waitForStart = true,
        bool requireOpen = true)
    {
        var faults = new TestOperationsFaults();
        configureFaults?.Invoke(faults);
        var services = ServerServices.Create(mode, Fixture.ServerSettings(), Logs, Time, services =>
        {
            services.AddSingleton<IOperationsFaults>(faults);
            services.AddSingleton(new OperationsSchedulerSettings(
                quartz => quartz.ConfigureScheduler(options =>
                {
                    options.InstanceId = instanceId;
                    options.IdleWaitTime = TimeSpan.FromSeconds(1);
                }),
                static clustering =>
                {
                    clustering.CheckinInterval = TimeSpan.FromSeconds(1);
                    clustering.CheckinMisfireThreshold = TimeSpan.FromSeconds(1);
                }));
            services.AddSingleton(Script);
            services.AddSingleton(new TestNode(instanceId));
            OperationsTestKinds.Register(services);
            ConfigureNodes?.Invoke(services);
        });

        var node = new OperationsNode(this, services, faults, instanceId, mode);
        _nodes.Add(node);
        if (requireOpen)
        {
            var readiness = await services.GetRequiredService<ReadinessMonitor>().CheckNowAsync(cancellationToken);
            Assert.Equal(ReadinessState.Open, readiness.State);
        }

        if (mode == RuntimeMode.Worker)
        {
            await node.StartHostedAsync(cancellationToken);
            if (waitForStart)
            {
                await PumpUntilAsync(() => Task.FromResult(node.Scheduler.IsStarted), cancellationToken);
            }
        }

        return node;
    }

    /// <summary>
    /// Waits until <paramref name="condition"/> holds. On the fake clock each round advances
    /// it by <paramref name="step"/> (default one second), up to <paramref name="fakeLimit"/>,
    /// and yields a little real time so the scheduler's loops run.
    /// </summary>
    public async Task PumpUntilAsync(
        Func<Task<bool>> condition,
        CancellationToken cancellationToken,
        TimeSpan? step = null,
        TimeSpan? fakeLimit = null)
    {
        var advance = step ?? TimeSpan.FromSeconds(1);
        var limit = fakeLimit ?? TimeSpan.FromMinutes(30);
        var advanced = TimeSpan.Zero;
        var started = DateTimeOffset.UtcNow;
        while (!await condition())
        {
            if (DateTimeOffset.UtcNow - started > RealTimeLimit)
            {
                throw new TimeoutException($"The condition did not hold within {RealTimeLimit} of real time.");
            }

            if (Clock is { } clock)
            {
                if (advanced >= limit)
                {
                    throw new TimeoutException($"The condition did not hold within {limit} of fake time.");
                }

                clock.Advance(advance);
                advanced += advance;
                await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
            }
            else
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }
    }

    /// <summary>
    /// Waits on real time alone until <paramref name="condition"/> holds, leaving the fake clock
    /// where it is, so nothing due later on it can fire meanwhile, however slowly the machine runs.
    /// </summary>
    public static async Task WaitWithoutAdvancingAsync(Func<Task<bool>> condition, CancellationToken cancellationToken)
    {
        var started = DateTimeOffset.UtcNow;
        while (!await condition())
        {
            if (DateTimeOffset.UtcNow - started > RealTimeLimit)
            {
                throw new TimeoutException($"The condition did not hold within {RealTimeLimit} of real time.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }

    /// <summary>Advances the fake clock by <paramref name="span"/> in steps, yielding between them.</summary>
    public async Task PumpForAsync(TimeSpan span, CancellationToken cancellationToken, TimeSpan? step = null)
    {
        var clock = Clock ?? throw new InvalidOperationException("Real time cannot be advanced.");
        var advance = step ?? TimeSpan.FromSeconds(1);
        for (var advanced = TimeSpan.Zero; advanced < span; advanced += advance)
        {
            clock.Advance(advance);
            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }
    }

    public Task<TestJobRow> WaitForJobAsync(
        long jobId,
        Func<TestJobRow, bool> condition,
        CancellationToken cancellationToken,
        TimeSpan? step = null,
        TimeSpan? fakeLimit = null)
    {
        return WaitAsync();

        async Task<TestJobRow> WaitAsync()
        {
            TestJobRow? row = null;
            await PumpUntilAsync(
                async () =>
                {
                    row = await OperationsTestDatabase.ReadJobAsync(Fixture, jobId, cancellationToken);
                    return row is not null && condition(row);
                },
                cancellationToken,
                step,
                fakeLimit);
            return row!;
        }
    }

    /// <summary>
    /// Asserts the case's common outcome: the business-effect count, the terminal state and
    /// attempts, and no orphaned trigger, fired entry, or recovery trigger for the job.
    /// </summary>
    public async Task<TestJobRow> AssertTerminalAsync(
        long jobId,
        string state,
        int attempts,
        long effects,
        CancellationToken cancellationToken)
    {
        var row = await WaitForJobAsync(jobId, candidate => candidate.State == state, cancellationToken);
        // Quartz removes a fired recovery trigger after its job finishes, so wait for that too.
        await PumpUntilAsync(
            async () => (await OperationsTestDatabase.AttemptTriggersAsync(Fixture, jobId, cancellationToken)).Count == 0 &&
                await OperationsTestDatabase.RecoveryTriggerCountAsync(Fixture, cancellationToken) == 0,
            cancellationToken,
            fakeLimit: TimeSpan.FromMinutes(2));
        Assert.Equal(state, row.State);
        Assert.Equal(attempts, row.Attempt);
        Assert.Equal(effects, await OperationsTestDatabase.EffectCountAsync(Fixture, jobId, cancellationToken));
        Assert.Empty(await OperationsTestDatabase.AttemptTriggersAsync(Fixture, jobId, cancellationToken));
        Assert.Equal(0, await OperationsTestDatabase.RecoveryTriggerCountAsync(Fixture, cancellationToken));
        Output.WriteLine($"job {jobId}: {row.State} after {row.Attempt} attempt(s); errors [{string.Join(" | ", row.Errors)}]");
        return row;
    }

    public async ValueTask DisposeAsync()
    {
        for (var index = _nodes.Count - 1; index >= 0; index--)
        {
            await _nodes[index].DisposeAsync();
        }
    }
}

/// <summary>One in-process node: a production provider for one runtime mode.</summary>
internal sealed class OperationsNode : IAsyncDisposable
{
    private readonly OperationsHarness _harness;
    private readonly List<IHostedService> _started = [];
    private bool _stopped;
    private bool _disposed;

    public OperationsNode(
        OperationsHarness harness,
        ServiceProvider services,
        TestOperationsFaults faults,
        string instanceId,
        RuntimeMode mode)
    {
        _harness = harness;
        Services = services;
        Faults = faults;
        InstanceId = instanceId;
        Mode = mode;
    }

    public ServiceProvider Services { get; }

    public TestOperationsFaults Faults { get; }

    public string InstanceId { get; }

    public RuntimeMode Mode { get; }

    internal OperationsScheduler Scheduler => Services.GetRequiredService<OperationsScheduler>();

    public IJobEnqueuer Enqueuer => Services.GetRequiredService<IJobEnqueuer>();

    public IJobRecovery Recovery => Services.GetRequiredService<IJobRecovery>();

    internal JobReconciler Reconciler => Services.GetRequiredService<JobReconciler>();

    /// <summary>
    /// A separate reconciler on this node's services, for driving passes by hand. On a web node,
    /// whose scheduler never starts and so never runs Quartz.NET's cluster recovery, its outcome
    /// rests on the reconciler's own database rules alone.
    /// </summary>
    internal JobReconciler CreateReconciler() => ActivatorUtilities.CreateInstance<JobReconciler>(Services);

    public async Task StartHostedAsync(CancellationToken cancellationToken)
    {
        foreach (var hosted in Services.GetServices<IHostedService>())
        {
            await hosted.StartAsync(cancellationToken);
            _started.Add(hosted);
        }
    }

    /// <summary>Enqueues on its own committed <c>READ COMMITTED</c> transaction.</summary>
    public async Task<JobSummary> EnqueueAsync(
        JobKind kind,
        string label,
        string? uniqueKey,
        CancellationToken cancellationToken,
        DateTimeOffset? scheduledAt = null) =>
        (await EnqueueArgsAsync(kind.Kind, new TestArgs(label), uniqueKey, cancellationToken, scheduledAt)).Job;

    /// <summary>
    /// Enqueues any registered kind on its own committed <c>READ COMMITTED</c> transaction,
    /// and returns the job with the enqueue's conflict flag.
    /// </summary>
    public async Task<(JobSummary Job, bool Conflict)> EnqueueArgsAsync<TArgs>(
        string kind,
        TArgs args,
        string? uniqueKey,
        CancellationToken cancellationToken,
        DateTimeOffset? scheduledAt = null)
    {
        var connection = Services.GetRequiredService<PlatformConnection>().ConnectionString;
        await using var npgsql = new NpgsqlConnection(connection);
        await npgsql.OpenAsync(cancellationToken);
        await using var transaction = await npgsql.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        using var result = await Enqueuer.EnqueueAsync(
            transaction,
            new JobRequest<TArgs>(kind, args, uniqueKey, scheduledAt),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (result.Job, result.Conflict);
    }

    /// <summary>A graceful stop: the host's stop path, which interrupts running attempts.</summary>
    public async Task StopAsync()
    {
        if (_stopped)
        {
            return;
        }

        _stopped = true;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        for (var index = _started.Count - 1; index >= 0; index--)
        {
            await _started[index].StopAsync(limit.Token);
        }
    }

    /// <summary>
    /// A process death: the node's fault seam fails every later write, and its scheduler
    /// stops without waiting, leaving its fired entries and its last check-in behind.
    /// </summary>
    public async Task CrashAsync()
    {
        Faults.MarkDead();
        var scheduler = await Scheduler.GetAsync(CancellationToken.None);
        await scheduler.Shutdown(false, CancellationToken.None);

        // The dead node's other hosted work (its reconciler) stops too; its worker service
        // finds the scheduler already shut down and writes nothing.
        await StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await StopAsync();
        Faults.Release();
        try
        {
            await Services.DisposeAsync();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _harness.Output.WriteLine($"node {InstanceId} dispose: {exception.GetType().Name}");
        }
    }
}
