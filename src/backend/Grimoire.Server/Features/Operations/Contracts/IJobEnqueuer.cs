using System.Data.Common;

namespace Grimoire.Server.Features.Operations.Contracts;

/// <summary>
/// Enqueues a job on the caller's open database transaction (design Decision 6): the
/// caller's business writes, the job row, and the new job's first execution trigger commit or
/// roll back together.
/// </summary>
public interface IJobEnqueuer
{
    /// <summary>
    /// Inserts the job, or returns the incomplete job already in its partition unchanged with
    /// <see cref="JobEnqueueResult.Conflict"/> set. A new job's trigger is scheduled as the last
    /// statement on <paramref name="transaction"/>, so the caller must issue no further
    /// statement on it before committing (the scheduler's store lock is held from then until
    /// the transaction ends), and must dispose the result after the commit or rollback.
    /// </summary>
    /// <param name="transaction">The caller's open transaction on the target database, which the server must report running at <c>READ COMMITTED</c>; any other level is refused, whatever the transaction object reports.</param>
    /// <param name="request">The job to enqueue.</param>
    /// <param name="cancellationToken">The cancellation instruction.</param>
    Task<JobEnqueueResult> EnqueueAsync<TArgs>(
        DbTransaction transaction,
        JobRequest<TArgs> request,
        CancellationToken cancellationToken);

    /// <summary>
    /// Like <see cref="EnqueueAsync{TArgs}(DbTransaction, JobRequest{TArgs}, CancellationToken)"/>,
    /// and calls <paramref name="beforeSchedule"/> exactly once on
    /// <paramref name="transaction"/>, after the new job's row is inserted or the partition's
    /// incomplete job is found, and before the new job's trigger is scheduled. A caller whose
    /// business row must link the job (a signal evaluation, design Decision 9) writes it there,
    /// so the schedule stays the transaction's last statement. Any exception it throws ends the
    /// enqueue before anything is scheduled; the caller then rolls the transaction back.
    /// </summary>
    Task<JobEnqueueResult> EnqueueAsync<TArgs>(
        DbTransaction transaction,
        JobRequest<TArgs> request,
        JobBeforeSchedule beforeSchedule,
        CancellationToken cancellationToken);
}

/// <summary>
/// The caller's last business writes in an enqueue transaction, given the job they link:
/// the new job (<paramref name="conflict"/> false) or the partition's existing incomplete job
/// (<paramref name="conflict"/> true, which gets no new trigger).
/// </summary>
public delegate Task JobBeforeSchedule(JobSummary job, bool conflict, CancellationToken cancellationToken);

/// <summary>A job to enqueue.</summary>
/// <param name="Kind">A kind registered with <see cref="OperationsRegistration.AddJobKind{TArgs, THandler}"/>.</param>
/// <param name="Args">The payload, stored as JSON with the kind's argument version.</param>
/// <param name="UniqueKey">The partition key; <c>null</c> never conflicts.</param>
/// <param name="ScheduledAt">A future first-attempt time (state <c>scheduled</c>); <c>null</c> is now.</param>
public sealed record JobRequest<TArgs>(
    string Kind,
    TArgs Args,
    string? UniqueKey,
    DateTimeOffset? ScheduledAt = null);

/// <summary>
/// The enqueued or reused job. For a new job it holds the scheduler's enlistment in the
/// caller's transaction; dispose it after that transaction commits or rolls back, so the
/// scheduler learns of the trigger once it is visible.
/// </summary>
public sealed class JobEnqueueResult : IDisposable
{
    private IDisposable? _enlistment;

    internal JobEnqueueResult(JobSummary job, bool conflict, IDisposable? enlistment)
    {
        Job = job;
        Conflict = conflict;
        _enlistment = enlistment;
    }

    /// <summary>The new job, or the existing incomplete job of the partition.</summary>
    public JobSummary Job { get; }

    /// <summary>Whether the partition already held an incomplete job, which is returned unchanged.</summary>
    public bool Conflict { get; }

    public void Dispose()
    {
        Interlocked.Exchange(ref _enlistment, null)?.Dispose();
    }
}
