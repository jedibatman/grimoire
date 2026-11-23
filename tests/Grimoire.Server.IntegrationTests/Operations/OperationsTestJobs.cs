using System.Collections.Concurrent;
using Grimoire.Server.Features.Operations.Contracts;
using Grimoire.Server.Features.Operations.Internal.Faults;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Operations;

/// <summary>
/// The test-only job kinds of the Decision 14 suite, standing in for the catalog kinds that
/// later slices declare. Every handler writes one row into <c>ops_test.effects</c>, the
/// business effect each case counts.
/// </summary>
internal static class OperationsTestKinds
{
    /// <summary>Completes on its business transaction; administrator-recoverable, three attempts.</summary>
    public static readonly JobKind Effect = new("test.effect", "test", AdministratorRecovery: true, MaxAttempts: 3);

    /// <summary>Commits its effect alone, so the runner completes the job afterwards.</summary>
    public static readonly JobKind Standalone = new("test.standalone", "test", MaxAttempts: 3);

    /// <summary>A <c>catalog.signal</c> stand-in: its own queue, partitioned on <c>global</c>.</summary>
    public static readonly JobKind Signal = new("test.signal", "test_signal", MaxAttempts: 3);

    /// <summary>One attempt only, so a failure discards it; administrator-recoverable.</summary>
    public static readonly JobKind Fragile = new("test.fragile", "test", AdministratorRecovery: true, MaxAttempts: 1);

    /// <summary>An unrelated queue, for the lock-hold case.</summary>
    public static readonly JobKind Serial = new("test.serial", "test_serial", MaxAttempts: 3);

    /// <summary>The production default of five attempts, for the timeout-to-discard case.</summary>
    public static readonly JobKind Patient = new("test.patient", "test", MaxAttempts: 5);

    public static void Register(IServiceCollection services)
    {
        services.AddJobKind<TestArgs, TestEffectHandler>(Effect);
        services.AddJobKind<TestArgs, TestStandaloneHandler>(Standalone);
        services.AddJobKind<TestArgs, TestEffectHandler>(Signal);
        services.AddJobKind<TestArgs, TestEffectHandler>(Serial);
        services.AddJobKind<TestArgs, TestEffectHandler>(Fragile);
        services.AddJobKind<TestArgs, TestEffectHandler>(Patient);
    }
}

internal sealed record TestArgs(string Label);

/// <summary>One handler invocation: the job, the attempt, and the node that ran it.</summary>
internal sealed record TestJobCall(long JobId, string Kind, int Attempt, string Node, string Label);

/// <summary>
/// The per-test script every node's handlers share: hooks that run before the business write
/// and after its commit, and the record of every invocation.
/// </summary>
internal sealed class TestJobScript
{
    public ConcurrentQueue<TestJobCall> Calls { get; } = new();

    /// <summary>Runs before the business write; may throw, wait, or honour the token.</summary>
    public Func<TestJobCall, CancellationToken, Task>? Before { get; set; }

    /// <summary>Runs after the business commit, before the handler returns.</summary>
    public Func<TestJobCall, CancellationToken, Task>? AfterCommit { get; set; }

    /// <summary>Jobs whose guarded in-transaction completion found the attempt lost.</summary>
    public ConcurrentQueue<long> LostCompletions { get; } = new();

    /// <summary>The handler's database work ignores cancellation, as an attempt whose cancellation did not take effect.</summary>
    public bool IgnoreCancellation { get; set; }

    public int CallsFor(long jobId) => Calls.Count(call => call.JobId == jobId);
}

/// <summary>The node a provider stands for, so effects and calls name their executor.</summary>
internal sealed record TestNode(string InstanceId);

/// <summary>Writes the effect and completes the job on the same business transaction.</summary>
internal sealed class TestEffectHandler(TestJobScript script, TestNode node, TargetPlatformConnection platform)
    : IJobHandler<TestArgs>
{
    public async Task HandleAsync(JobExecution<TestArgs> execution, CancellationToken cancellationToken)
    {
        var call = new TestJobCall(execution.JobId, execution.Kind, execution.Attempt, node.InstanceId, execution.Args.Label);
        script.Calls.Enqueue(call);
        if (script.Before is { } before)
        {
            await before(call, cancellationToken);
        }

        var token = script.IgnoreCancellation ? CancellationToken.None : cancellationToken;
        await using var connection = new NpgsqlConnection(platform.ConnectionString);
        await connection.OpenAsync(token);
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, token);
        await OperationsTestDatabase.InsertEffectAsync(connection, transaction, call, token);
        try
        {
            await execution.CompleteAsync(transaction, token);
        }
        catch (JobAttemptLostException)
        {
            script.LostCompletions.Enqueue(call.JobId);
            throw;
        }

        await transaction.CommitAsync(token);

        if (script.AfterCommit is { } after)
        {
            await after(call, cancellationToken);
        }
    }
}

/// <summary>Commits the effect on its own; the runner records completion afterwards.</summary>
internal sealed class TestStandaloneHandler(TestJobScript script, TestNode node, TargetPlatformConnection platform)
    : IJobHandler<TestArgs>
{
    public async Task HandleAsync(JobExecution<TestArgs> execution, CancellationToken cancellationToken)
    {
        var call = new TestJobCall(execution.JobId, execution.Kind, execution.Attempt, node.InstanceId, execution.Args.Label);
        script.Calls.Enqueue(call);
        if (script.Before is { } before)
        {
            await before(call, cancellationToken);
        }

        await using var connection = new NpgsqlConnection(platform.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await OperationsTestDatabase.InsertEffectAsync(connection, null, call, cancellationToken);

        if (script.AfterCommit is { } after)
        {
            await after(call, cancellationToken);
        }
    }
}

/// <summary>A simulated process death: nothing this node does afterwards reaches the database.</summary>
internal sealed class SimulatedCrashException : Exception
{
    public SimulatedCrashException()
        : base("simulated crash")
    {
    }
}

/// <summary>
/// The test-only fault-point seam. A point can throw or wait at a gate; once the node is
/// marked dead, every point throws <see cref="SimulatedCrashException"/>, so a fire left
/// running on a crashed node never writes job state.
/// </summary>
internal sealed class TestOperationsFaults : IOperationsFaults
{
    private readonly ConcurrentDictionary<OperationsFaultPoint, Func<long, CancellationToken, Task>> _actions = new();
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool Dead { get; private set; }

    /// <summary>Completes once a fire reaches a <see cref="HoldUntilCrash"/> point.</summary>
    public TaskCompletionSource<long> Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void On(OperationsFaultPoint point, Func<long, CancellationToken, Task> action) => _actions[point] = action;

    public void Clear(OperationsFaultPoint point) => _actions.TryRemove(point, out _);

    /// <summary>The fire stops at <paramref name="point"/> and stays there until the node is torn down.</summary>
    public void HoldUntilCrash(OperationsFaultPoint point)
    {
        On(point, async (jobId, _) =>
        {
            Reached.TrySetResult(jobId);
            await _released.Task;
        });
    }

    public void MarkDead() => Dead = true;

    /// <summary>Lets held fires unwind; on a dead node they throw before writing anything.</summary>
    public void Release() => _released.TrySetResult();

    public async ValueTask AtAsync(OperationsFaultPoint point, long jobId, CancellationToken cancellationToken)
    {
        if (Dead)
        {
            throw new SimulatedCrashException();
        }

        if (_actions.TryGetValue(point, out var action))
        {
            await action(jobId, cancellationToken);
        }

        if (Dead)
        {
            throw new SimulatedCrashException();
        }
    }
}
