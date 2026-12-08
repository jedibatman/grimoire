using System.Data;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Collection.Internal.Mutation;

/// <summary>How one attempt of a collection mutation ends.</summary>
internal abstract record CollectionMutationAttempt<TResult>
{
    private CollectionMutationAttempt()
    {
    }

    /// <summary>Roll back and answer <see cref="Result"/>.</summary>
    public sealed record Done(TResult Result) : CollectionMutationAttempt<TResult>;

    /// <summary>Roll back and run the whole mutation again.</summary>
    public sealed record Retry(string Reason) : CollectionMutationAttempt<TResult>;

    /// <summary>
    /// Commit, then call <see cref="Committed"/> with the mutation's start timestamp. It builds
    /// the answer and logs the kind's commit event; observers are notified after it.
    /// </summary>
    public sealed record Commit(Func<long, CancellationToken, Task<TResult>> Committed) : CollectionMutationAttempt<TResult>;
}

/// <summary>How one mutation kind answers the outcomes the runner decides itself.</summary>
internal interface ICollectionMutationAnswers<TResult>
{
    /// <summary>A refusal the body chose, after rollback; logs the kind's refusal event.</summary>
    TResult Refused(TResult result);

    /// <summary>A referenced catalog print was removed before commit (its foreign key failed).</summary>
    TResult PrintReferenceRemoved();

    /// <summary>The owner was removed before commit (its foreign key failed).</summary>
    TResult OwnerRemoved();

    /// <summary>The second retryable failure (event 1714 is already logged).</summary>
    TResult Conflict();

    /// <summary>The collection gate failed inside the mutation.</summary>
    TResult Unavailable(CollectionState state);
}

/// <summary>
/// The collection mutation transaction every mutation kind shares. Each attempt runs in one
/// <c>READ COMMITTED</c> transaction that first takes the owner's advisory lock, then runs the
/// kind's body. A deadlock, or a body that asks to retry, runs the whole mutation once more
/// (event 1713); a second one answers the kind's conflict (event 1714). A foreign-key failure
/// on the print or owner reference, and a gate failure, answer as the kind maps them. After a
/// commit the kind builds its answer and logs its event, then observers are notified once with
/// <paramref name="observerKind"/>. The runner logs under its caller's logger category.
/// </summary>
internal sealed class CollectionMutationRunner(
    IDbContextFactory<CollectionDbContext> contexts,
    ICollectionStateProbe probe,
    CollectionMutationNotifier notifier,
    ICollectionFaults faults,
    TimeProvider time,
    ILogger logger)
{
    public const int MaximumAttempts = 2;

    private const string DeadlockSqlState = "40P01";
    private const string ForeignKeySqlState = "23503";
    private const string PrintForeignKey = "cards_catalog_print_id_fkey";
    private const string OwnerForeignKey = "cards_user_id_fkey";
    private const string DeadlockReason = "deadlock";

    /// <param name="observerKind">The kind observers are told about.</param>
    /// <param name="token">The kind token the retry events log.</param>
    public async Task<TResult> RunAsync<TResult>(
        Guid ownerId,
        CollectionMutationKind observerKind,
        string token,
        string transport,
        ICollectionMutationAnswers<TResult> answers,
        Func<CollectionDbContext, int, CancellationToken, Task<CollectionMutationAttempt<TResult>>> body,
        CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        for (var attempt = 1; ; attempt++)
        {
            string retryReason;
            CollectionMutationAttempt<TResult>.Commit? committed = null;
            try
            {
                await using var context = await contexts.CreateDbContextAsync(cancellationToken);
                await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await CollectionLocks.AcquireOwnerAsync(context, ownerId, cancellationToken);
                await faults.AtAsync(CollectionFaultPoint.AfterOwnerLock, attempt, cancellationToken);

                var outcome = await body(context, attempt, cancellationToken);
                switch (outcome)
                {
                    case CollectionMutationAttempt<TResult>.Done done:
                        await transaction.RollbackAsync(cancellationToken);
                        return answers.Refused(done.Result);
                    case CollectionMutationAttempt<TResult>.Retry retry:
                        await transaction.RollbackAsync(cancellationToken);
                        retryReason = retry.Reason;
                        break;
                    case CollectionMutationAttempt<TResult>.Commit commit:
                        await faults.AtAsync(CollectionFaultPoint.BeforeCommit, attempt, cancellationToken);
                        await transaction.CommitAsync(cancellationToken);
                        committed = commit;
                        retryReason = string.Empty;
                        break;
                    default:
                        throw new InvalidOperationException("Unknown mutation attempt outcome.");
                }
            }
            catch (Exception exception) when (SqlState(exception) is { SqlState: DeadlockSqlState })
            {
                retryReason = DeadlockReason;
            }
            catch (Exception exception) when (SqlState(exception) is { SqlState: ForeignKeySqlState, ConstraintName: PrintForeignKey })
            {
                return answers.PrintReferenceRemoved();
            }
            catch (Exception exception) when (SqlState(exception) is { SqlState: ForeignKeySqlState, ConstraintName: OwnerForeignKey })
            {
                return answers.OwnerRemoved();
            }
            catch (ReadOnlyCommandRejectedException)
            {
                var state = await probe.ObserveAsync(cancellationToken);
                return answers.Unavailable(state.IsAvailable ? CollectionState.Incompatible : state.State);
            }

            if (committed is not null)
            {
                var result = await committed.Committed(started, cancellationToken);
                await notifier.NotifyAsync(ownerId, observerKind, cancellationToken);
                return result;
            }

            if (attempt >= MaximumAttempts)
            {
                DiagnosticEvents.CollectionMutationRetryExhausted(logger, transport, token, attempt);
                return answers.Conflict();
            }

            DiagnosticEvents.CollectionMutationRetried(logger, transport, token, attempt, retryReason);
        }
    }

    /// <summary>The mutation timestamp: UTC, whole seconds, stored without a zone.</summary>
    public DateTime Now()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }

    /// <summary>A <see cref="TimeProvider"/> timestamp for <see cref="ElapsedMilliseconds"/>.</summary>
    public long Timestamp() => time.GetTimestamp();

    /// <summary>Milliseconds since <paramref name="started"/>, a <see cref="TimeProvider"/> timestamp.</summary>
    public double ElapsedMilliseconds(long started) => time.GetElapsedTime(started).TotalMilliseconds;

    private static PostgresException? SqlState(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException postgres)
            {
                return postgres;
            }
        }

        return null;
    }
}
