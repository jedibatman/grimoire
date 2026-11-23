using System.Data;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Grimoire.Server.Features.Collection.Internal.Mutation;

/// <summary>
/// The collection mutation service (migrate-collection design Decisions 3, 4, and 5). Each
/// mutation runs in one <c>READ COMMITTED</c> transaction: the owner's advisory lock, an
/// unlocked read of the addressed copy and its group, the referenced print under
/// <c>FOR KEY SHARE</c>, the copy and group re-read <c>FOR UPDATE</c> and re-verified, the
/// changeset, then one set-based update, delete, and insert. A deadlock, or a re-verification
/// that needs a print the attempt did not lock, retries the whole mutation once (event 1713);
/// a second one answers <see cref="CollectionMutationOutcome.Conflict"/> (event 1714).
/// Observers run after commit.
/// </summary>
internal sealed class CollectionMutationService(
    IDbContextFactory<CollectionDbContext> contexts,
    ICatalogPrintLookup prints,
    CollectionSummaries summaries,
    ICollectionStateProbe probe,
    CollectionMutationNotifier notifier,
    ICollectionFaults faults,
    TimeProvider time,
    ILogger<CollectionMutationService> logger) : ICollectionMutationService
{
    public const int MaximumAttempts = 2;

    private const string DeadlockSqlState = "40P01";
    private const string ForeignKeySqlState = "23503";
    private const string PrintForeignKey = "cards_catalog_print_id_fkey";
    private const string OwnerForeignKey = "cards_user_id_fkey";
    private const string DeadlockReason = "deadlock";
    private const string ReverifyReason = "reverify";
    private const string CardField = "card";

    public Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        var parameters = CollectionCastingProductRule.Cast(card);
        return RunAsync(ownerId, CollectionMutationKind.Create, transport, displayLocale, async (context, attempt, ct) =>
        {
            var current = CollectionCardFields.New;
            var resolution = await ResolveAsync(context, CollectionChangesetProductRule.RequestedPrint(parameters, current), ct);
            await faults.AtAsync(CollectionFaultPoint.AfterPrintResolved, attempt, ct);

            var result = CollectionChangesetProductRule.Apply(current, isNew: true, parameters, resolution);
            if (!result.IsValid)
            {
                return new Attempt.Done(new CollectionMutationOutcome.Invalid(result.Errors));
            }

            var draft = result.ToDraft();
            var ids = Enumerable.Range(0, draft.Quantity).Select(static _ => Guid.NewGuid()).ToArray();
            await CollectionSql.InsertCopiesAsync(context, ownerId, ids, Identity(draft), Now(), ct);
            await faults.AtAsync(CollectionFaultPoint.AfterInsert, attempt, ct);

            var representative = CollectionResizingProductRule.Lowest(ids);
            var group = await CollectionSql.ReadGroupOfCopyAsync(context, ownerId, representative, ct)
                ?? throw new InvalidOperationException("A created group was not readable in its own transaction.");
            return new Attempt.Commit(group, representative, ids.Length, 0);
        }, cancellationToken);
    }

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken)
    {
        CollectionCardParams? parameters = null;
        return RunAsync(ownerId, CollectionMutationKind.Update, transport, displayLocale, async (context, attempt, ct) =>
        {
            // Step 3: the addressed copy and its group, unlocked. Ownership comes before the
            // card member's type.
            var copy = await CollectionSql.ReadCopyAsync(context, ownerId, cardId, lockRow: false, ct);
            if (copy is null)
            {
                return new Attempt.Done(new CollectionMutationOutcome.NotFound());
            }

            if (card.ValueKind != JsonValueKind.Object)
            {
                return new Attempt.Done(new CollectionMutationOutcome.MalformedCard());
            }

            parameters ??= CollectionCastingProductRule.Cast(card);
            var group = await CollectionSql.ReadGroupRowsAsync(context, ownerId, CollectionGroupIdentity.Of(copy), lockRows: false, ct);
            var request = CollectionChangesetProductRule.RequestedPrint(parameters, Fields(copy, group.Count));

            // Step 4: the print first.
            var resolution = await ResolveAsync(context, request, ct);
            await faults.AtAsync(CollectionFaultPoint.AfterPrintResolved, attempt, ct);

            // Step 5: the rows second, re-verified.
            var locked = await CollectionSql.ReadCopyAsync(context, ownerId, cardId, lockRow: true, ct);
            if (locked is null)
            {
                return new Attempt.Done(new CollectionMutationOutcome.NotFound());
            }

            var lockedGroup = await CollectionSql.ReadGroupRowsAsync(context, ownerId, CollectionGroupIdentity.Of(locked), lockRows: true, ct);
            var current = Fields(locked, lockedGroup.Count);
            var lockedRequest = CollectionChangesetProductRule.RequestedPrint(parameters, current);
            if (lockedRequest != request)
            {
                if (lockedRequest.Kind == CollectionPrintRequestKind.Lookup)
                {
                    return new Attempt.Retry(ReverifyReason);
                }

                resolution = lockedRequest.Kind == CollectionPrintRequestKind.None
                    ? CollectionPrintResolution.None
                    : CollectionPrintResolution.Malformed;
            }

            await faults.AtAsync(CollectionFaultPoint.AfterRowsLocked, attempt, ct);

            var result = CollectionChangesetProductRule.Apply(current, isNew: false, parameters, resolution);
            if (!result.IsValid)
            {
                return new Attempt.Done(new CollectionMutationOutcome.Invalid(result.Errors));
            }

            // Step 6: set-based writes.
            var draft = result.ToDraft();
            var plan = CollectionResizingProductRule.Plan(
                [.. lockedGroup.Select(static row => new CollectionCopy(row.Id, row.InsertedAt))],
                cardId,
                draft.Quantity);
            var values = Identity(draft);
            var now = Now();
            if (plan.Keep.Count > 0)
            {
                await CollectionSql.UpdateCopiesAsync(context, ownerId, plan.Keep, values, now, ct);
                await faults.AtAsync(CollectionFaultPoint.AfterUpdate, attempt, ct);
            }

            if (plan.Drop.Count > 0)
            {
                await CollectionSql.DeleteCopiesAsync(context, ownerId, plan.Drop, ct);
                await faults.AtAsync(CollectionFaultPoint.AfterDelete, attempt, ct);
            }

            if (plan.AdditionalCount > 0)
            {
                var ids = Enumerable.Range(0, plan.AdditionalCount).Select(static _ => Guid.NewGuid()).ToArray();
                await CollectionSql.InsertCopiesAsync(context, ownerId, ids, values, now, ct);
                await faults.AtAsync(CollectionFaultPoint.AfterInsert, attempt, ct);
            }

            var resulting = await CollectionSql.ReadGroupOfCopyAsync(context, ownerId, cardId, ct)
                ?? throw new InvalidOperationException("An updated group was not readable in its own transaction.");
            return new Attempt.Commit(resulting, cardId, plan.AdditionalCount, plan.Drop.Count);
        }, cancellationToken);
    }

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken) =>
        RunAsync(ownerId, CollectionMutationKind.Delete, transport, string.Empty, async (context, attempt, ct) =>
        {
            if (await CollectionSql.ReadCopyAsync(context, ownerId, cardId, lockRow: false, ct) is null)
            {
                return new Attempt.Done(new CollectionMutationOutcome.NotFound());
            }

            var locked = await CollectionSql.ReadCopyAsync(context, ownerId, cardId, lockRow: true, ct);
            if (locked is null)
            {
                return new Attempt.Done(new CollectionMutationOutcome.NotFound());
            }

            var group = await CollectionSql.ReadGroupRowsAsync(context, ownerId, CollectionGroupIdentity.Of(locked), lockRows: true, ct);
            await faults.AtAsync(CollectionFaultPoint.AfterRowsLocked, attempt, ct);

            await CollectionSql.DeleteCopiesAsync(context, ownerId, [.. group.Select(static row => row.Id)], ct);
            await faults.AtAsync(CollectionFaultPoint.AfterDelete, attempt, ct);
            return new Attempt.Commit(null, cardId, 0, group.Count);
        }, cancellationToken);

    private async Task<CollectionMutationOutcome> RunAsync(
        Guid ownerId,
        CollectionMutationKind kind,
        string transport,
        string displayLocale,
        Func<CollectionDbContext, int, CancellationToken, Task<Attempt>> body,
        CancellationToken cancellationToken)
    {
        var token = CollectionMutationNotifier.KindToken(kind);
        var started = time.GetTimestamp();
        for (var attempt = 1; ; attempt++)
        {
            string retryReason;
            Attempt.Commit? committed = null;
            try
            {
                await using var context = await contexts.CreateDbContextAsync(cancellationToken);
                await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                await CollectionLocks.AcquireOwnerAsync(context, ownerId, cancellationToken);
                await faults.AtAsync(CollectionFaultPoint.AfterOwnerLock, attempt, cancellationToken);

                var outcome = await body(context, attempt, cancellationToken);
                switch (outcome)
                {
                    case Attempt.Done done:
                        await transaction.RollbackAsync(cancellationToken);
                        return Refused(done.Outcome, transport, token);
                    case Attempt.Retry retry:
                        await transaction.RollbackAsync(cancellationToken);
                        retryReason = retry.Reason;
                        break;
                    case Attempt.Commit commit:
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
                TargetDiagnosticEvents.CollectionPrintLockBackstopHit(logger, transport, token);
                return Refused(
                    new CollectionMutationOutcome.Invalid(new Dictionary<string, IReadOnlyList<string>>
                    {
                        [CollectionFieldNames.CatalogPrintId] = [CollectionChangesetProductRule.UnknownPrint]
                    }),
                    transport,
                    token);
            }
            catch (Exception exception) when (SqlState(exception) is { SqlState: ForeignKeySqlState, ConstraintName: OwnerForeignKey })
            {
                return Refused(new CollectionMutationOutcome.NotFound(), transport, token);
            }
            catch (ReadOnlyCommandRejectedException)
            {
                var state = await probe.ObserveAsync(cancellationToken);
                return new CollectionMutationOutcome.Unavailable(
                    state.IsAvailable ? CollectionState.Incompatible : state.State);
            }

            if (committed is not null)
            {
                return await CommittedAsync(committed, ownerId, kind, transport, token, displayLocale, started, cancellationToken);
            }

            if (attempt >= MaximumAttempts)
            {
                TargetDiagnosticEvents.CollectionMutationRetryExhausted(logger, transport, token, attempt);
                return new CollectionMutationOutcome.Conflict();
            }

            TargetDiagnosticEvents.CollectionMutationRetried(logger, transport, token, attempt, retryReason);
        }
    }

    private async Task<CollectionMutationOutcome> CommittedAsync(
        Attempt.Commit commit,
        Guid ownerId,
        CollectionMutationKind kind,
        string transport,
        string token,
        string displayLocale,
        long started,
        CancellationToken cancellationToken)
    {
        CollectionMutationOutcome outcome;
        var groupSize = 0;
        if (commit.Group is { } row)
        {
            var group = (await summaries.ValueAsync([row], cancellationToken))[0];
            groupSize = group.CopyCount;
            outcome = new CollectionMutationOutcome.Succeeded(summaries.Summary(group, commit.Id, displayLocale));
        }
        else
        {
            outcome = new CollectionMutationOutcome.Deleted();
        }

        TargetDiagnosticEvents.CollectionMutationCommitted(
            logger,
            transport,
            token,
            commit.Added,
            commit.Removed,
            groupSize,
            time.GetElapsedTime(started).TotalMilliseconds);
        await notifier.NotifyAsync(ownerId, kind, cancellationToken);
        return outcome;
    }

    private CollectionMutationOutcome Refused(CollectionMutationOutcome outcome, string transport, string token)
    {
        switch (outcome)
        {
            case CollectionMutationOutcome.NotFound:
                TargetDiagnosticEvents.CollectionCardNotFound(logger, transport, token);
                break;
            case CollectionMutationOutcome.Invalid invalid:
                TargetDiagnosticEvents.CollectionMutationRejected(logger, transport, token, invalid.Errors.Keys);
                break;
            case CollectionMutationOutcome.MalformedCard:
                TargetDiagnosticEvents.CollectionMutationRejected(logger, transport, token, [CardField]);
                break;
        }

        return outcome;
    }

    private async Task<CollectionPrintResolution> ResolveAsync(
        CollectionDbContext context,
        CollectionPrintRequest request,
        CancellationToken cancellationToken)
    {
        switch (request.Kind)
        {
            case CollectionPrintRequestKind.None:
                return CollectionPrintResolution.None;
            case CollectionPrintRequestKind.Malformed:
                return CollectionPrintResolution.Malformed;
            default:
                var transaction = context.Database.CurrentTransaction?.GetDbTransaction()
                    ?? throw new InvalidOperationException("The print lock needs the mutation's open transaction.");
                var print = await prints.ResolveForReferenceAsync(request.Id, transaction, cancellationToken);
                return print is null ? CollectionPrintResolution.NotFound : CollectionPrintResolution.Found(print);
        }
    }

    /// <summary>The mutation timestamp: Phoenix's <c>:utc_datetime</c>, whole seconds, stored without a zone.</summary>
    private DateTime Now()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return new DateTime(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Unspecified);
    }

    private static CollectionCardFields Fields(CollectionCardRow copy, int copyCount) =>
        new(copy.CatalogPrintId, copy.Game, copy.Name, copy.SetCode, copy.CollectorNumber, copyCount, copy.Finish, copy.Condition, copy.Notes);

    private static CollectionGroupIdentity Identity(CollectionCardDraft draft) =>
        new(draft.Game, draft.Name, draft.SetCode, draft.CollectorNumber, draft.CatalogPrintId, draft.Finish, draft.Condition, draft.Notes);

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

    private abstract record Attempt
    {
        private Attempt()
        {
        }

        /// <summary>Roll back and answer <see cref="Outcome"/>.</summary>
        public sealed record Done(CollectionMutationOutcome Outcome) : Attempt;

        /// <summary>Roll back and run the whole mutation again.</summary>
        public sealed record Retry(string Reason) : Attempt;

        /// <summary>Commit; <see cref="Group"/> is the resulting group, or null after a delete.</summary>
        public sealed record Commit(CollectionGroupRow? Group, Guid Id, int Added, int Removed) : Attempt;
    }
}
