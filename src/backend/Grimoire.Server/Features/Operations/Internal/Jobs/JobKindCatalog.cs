using System.Data.Common;
using System.Reflection;
using System.Text.Json;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.Features.Operations.Internal.Jobs;

/// <summary>The declared job kinds, by name, with the dispatch that runs each one's handler.</summary>
internal sealed class JobKindCatalog
{
    private static readonly MethodInfo InvokeDefinition = typeof(JobKindCatalog)
        .GetMethod(nameof(InvokeAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly Dictionary<string, JobKindEntry> _kinds;

    public JobKindCatalog(IEnumerable<JobKindRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(registrations);

        _kinds = new Dictionary<string, JobKindEntry>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            if (!_kinds.TryAdd(registration.Kind.Kind, new JobKindEntry(registration, CreateDispatch(registration))))
            {
                throw new InvalidOperationException($"The job kind {registration.Kind.Kind} is declared more than once.");
            }
        }

        Queues = [.. _kinds.Values.Select(static entry => entry.Kind.Queue).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        AdministratorRecoverableKinds = [.. _kinds.Values
            .Where(static entry => entry.Kind.AdministratorRecovery)
            .Select(static entry => entry.Kind.Kind)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>Every queue a declared kind runs on; each gets one durable runner job.</summary>
    public IReadOnlyList<string> Queues { get; }

    /// <summary>The kinds administrator retry, cancel, and the stale scan apply to.</summary>
    public IReadOnlyList<string> AdministratorRecoverableKinds { get; }

    public JobKindEntry? Find(string kind) => _kinds.GetValueOrDefault(kind);

    public JobKindEntry Require(string kind) =>
        Find(kind) ?? throw new ArgumentException($"The job kind {kind} is not declared.", nameof(kind));

    private static JobDispatch CreateDispatch(JobKindRegistration registration)
    {
        if (!typeof(IJobHandler<>).MakeGenericType(registration.ArgsType).IsAssignableFrom(registration.HandlerType))
        {
            throw new InvalidOperationException(
                $"The handler for {registration.Kind.Kind} does not handle its argument type.");
        }

        return InvokeDefinition.MakeGenericMethod(registration.ArgsType).CreateDelegate<JobDispatch>();
    }

    /// <summary>
    /// Deserializes the arguments (malformed arguments are <see cref="InvalidJobArgumentsException"/>),
    /// runs the handler, and reports whether it completed the job on its own transaction.
    /// </summary>
    private static async Task<bool> InvokeAsync<TArgs>(
        IServiceProvider services,
        Type handlerType,
        JobAttemptIdentity attempt,
        string argsJson,
        Func<DbTransaction, CancellationToken, Task> complete,
        CancellationToken cancellationToken)
    {
        TArgs args;
        try
        {
            args = JsonSerializer.Deserialize<TArgs>(argsJson, JobArgsJson.Options)
                ?? throw new InvalidJobArgumentsException("malformed arguments: null payload");
        }
        catch (JsonException exception)
        {
            // The path names the member; the payload itself is never recorded.
            throw new InvalidJobArgumentsException(
                exception.Path is { Length: > 0 } path ? $"malformed arguments at {path}" : "malformed arguments",
                exception);
        }

        var handler = (IJobHandler<TArgs>)services.GetRequiredService(handlerType);
        var completedInTransaction = false;
        var execution = new JobExecution<TArgs>(
            attempt.JobId,
            attempt.Kind,
            attempt.Attempt,
            attempt.MaxAttempts,
            args,
            async (transaction, token) =>
            {
                await complete(transaction, token);
                completedInTransaction = true;
            });
        await handler.HandleAsync(execution, cancellationToken);
        return completedInTransaction;
    }
}

internal delegate Task<bool> JobDispatch(
    IServiceProvider services,
    Type handlerType,
    JobAttemptIdentity attempt,
    string argsJson,
    Func<DbTransaction, CancellationToken, Task> complete,
    CancellationToken cancellationToken);

internal sealed record JobKindEntry(JobKindRegistration Registration, JobDispatch Dispatch)
{
    public JobKind Kind => Registration.Kind;
}

/// <summary>The claimed attempt a runner fire owns.</summary>
internal sealed record JobAttemptIdentity(long JobId, string Kind, string Queue, int Attempt, int MaxAttempts);
