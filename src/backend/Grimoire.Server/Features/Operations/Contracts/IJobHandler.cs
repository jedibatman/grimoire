using System.Data.Common;

namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// Runs one attempt of a job kind, registered once per kind with
/// <see cref="OperationsRegistration.AddJobKind{TArgs, THandler}"/> (design Decision 6).
/// <list type="bullet">
/// <item>A handler with a final business transaction calls
/// <see cref="JobExecution{TArgs}.CompleteAsync"/> on it as its last write before commit, so
/// the job becomes <c>completed</c> with its business effect. Otherwise the runner marks the
/// job completed after the handler returns, and the handler's domain operation must be
/// idempotent.</item>
/// <item>Any exception is an attempt failure: the job is retried after its backoff or
/// discarded. <see cref="InvalidJobArgumentsException"/> cancels the job instead.</item>
/// <item>The cancellation token ends the attempt at its one-hour timeout or at worker
/// shutdown; every database command and HTTP call must have its own timeout and honour it.</item>
/// </list>
/// </summary>
public interface IJobHandler<TArgs>
{
    Task HandleAsync(JobExecution<TArgs> execution, CancellationToken cancellationToken);
}

/// <summary>One claimed attempt of a job.</summary>
public sealed class JobExecution<TArgs>
{
    private readonly Func<DbTransaction, CancellationToken, Task> _complete;

    internal JobExecution(
        long jobId,
        string kind,
        int attempt,
        int maxAttempts,
        TArgs args,
        Func<DbTransaction, CancellationToken, Task> complete)
    {
        JobId = jobId;
        Kind = kind;
        Attempt = attempt;
        MaxAttempts = maxAttempts;
        Args = args;
        _complete = complete;
    }

    public long JobId { get; }

    public string Kind { get; }

    /// <summary>The attempt this execution claimed, starting at 1.</summary>
    public int Attempt { get; }

    public int MaxAttempts { get; }

    public TArgs Args { get; }

    /// <summary>
    /// Marks the job <c>completed</c> on the handler's final business transaction, guarded on
    /// this attempt still owning the job. When the attempt no longer owns it (a stale scan or a
    /// recovery took it), this throws <see cref="JobAttemptLostException"/>, and the handler
    /// must let it propagate so its business transaction rolls back.
    /// </summary>
    public Task CompleteAsync(DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return _complete(transaction, cancellationToken);
    }
}

/// <summary>
/// The attempt's guarded final write changed no row: the job is no longer <c>executing</c> at
/// this attempt. The handler's business transaction must roll back.
/// </summary>
public sealed class JobAttemptLostException : Exception
{
    public JobAttemptLostException()
        : base("The attempt no longer owns its job.")
    {
    }

    public JobAttemptLostException(string message)
        : base(message)
    {
    }

    public JobAttemptLostException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The job's arguments are malformed: the job is cancelled with this message recorded in its
/// errors, and no domain audit is created (design Decision 6).
/// </summary>
public sealed class InvalidJobArgumentsException : Exception
{
    public InvalidJobArgumentsException()
        : base("The job arguments are malformed.")
    {
    }

    public InvalidJobArgumentsException(string message)
        : base(message)
    {
    }

    public InvalidJobArgumentsException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
