using System.Data.Common;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Decks.Internal.Construction;

/// <summary>One attempt of a construction mutation: its context, open transaction, and attempt number.</summary>
internal sealed class DeckMutationAttempt(
    DecksDbContext context,
    DbTransaction transaction,
    DeckMutationKind kind,
    int number,
    IDeckConstructionFaults faults)
{
    public DecksDbContext Context { get; } = context;

    /// <summary>The attempt's transaction, for the Catalog contracts that run on it.</summary>
    public DbTransaction Transaction { get; } = transaction;

    /// <summary>1, or 2 for the single retry.</summary>
    public int Number { get; } = number;

    public ValueTask FaultAsync(DeckConstructionFaultPoint point, CancellationToken cancellationToken) =>
        faults.AtAsync(point, kind, Number, cancellationToken);
}

/// <summary>What an attempt decided: its answer, and whether to commit or roll back.</summary>
internal readonly record struct DeckAttemptResult<T>(T Value, bool Commit)
{
    public static DeckAttemptResult<T> Committed(T value) => new(value, Commit: true);

    public static DeckAttemptResult<T> RolledBack(T value) => new(value, Commit: false);
}

/// <summary>How a mutation run ended.</summary>
internal enum DeckMutationEnd
{
    /// <summary>An attempt returned and committed or rolled back as it decided.</summary>
    Completed,

    /// <summary>Both attempts failed with <c>40P01</c>; nothing was written.</summary>
    DeadlockedTwice,

    /// <summary>A write hit a catalog foreign key (<c>23503</c>); the attempt rolled back.</summary>
    CatalogReferenceViolated
}

/// <summary>
/// The end of a run, the last attempt's answer when it completed, the attempts made, and
/// whether the last attempt committed.
/// </summary>
internal readonly record struct DeckMutationRun<T>(DeckMutationEnd End, T? Value, int Attempts, bool Committed)
{
    /// <summary>True when a second attempt ran, so the deadlock-retry event may fire.</summary>
    public bool Retried => Attempts > 1;
}

/// <summary>
/// Runs a construction mutation in a <c>READ COMMITTED</c> transaction and retries it once,
/// from the start in a new transaction, when an attempt fails with <c>40P01</c>. The body
/// takes its own locks; the runner calls the
/// <see cref="DeckConstructionFaultPoint.BeforeCommit"/> fault point and commits only an
/// attempt that asks to.
/// </summary>
internal sealed class DeckMutationRunner(IDbContextFactory<DecksDbContext> contexts, IDeckConstructionFaults faults)
{
    public const int MaximumAttempts = 2;

    public async Task<DeckMutationRun<T>> RunAsync<T>(
        DeckMutationKind kind,
        Func<DeckMutationAttempt, CancellationToken, Task<DeckAttemptResult<T>>> body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var context = await contexts.CreateDbContextAsync(cancellationToken);
                await using var transaction = await context.Database.BeginTransactionAsync(
                    DeckIsolation.Mutation,
                    cancellationToken);
                var scope = new DeckMutationAttempt(context, transaction.GetDbTransaction(), kind, attempt, faults);
                var result = await body(scope, cancellationToken);
                if (result.Commit)
                {
                    await scope.FaultAsync(DeckConstructionFaultPoint.BeforeCommit, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                else
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return new DeckMutationRun<T>(DeckMutationEnd.Completed, result.Value, attempt, result.Commit);
            }
            catch (Exception exception) when (DeckSqlStates.IsDeadlock(exception))
            {
                if (attempt >= MaximumAttempts)
                {
                    return new DeckMutationRun<T>(DeckMutationEnd.DeadlockedTwice, default, attempt, Committed: false);
                }
            }
            catch (Exception exception) when (DeckSqlStates.IsCatalogForeignKeyViolation(exception))
            {
                return new DeckMutationRun<T>(DeckMutationEnd.CatalogReferenceViolated, default, attempt, Committed: false);
            }
        }
    }
}
