using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Features.Collection.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Grimoire.Server.Features.Collection.Internal.Mutation;

/// <summary>
/// The collection mutation service. Each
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
    ILogger<CollectionMutationService> logger) : ICollectionMutationService, ICollectionAddUndo
{
    private const string ReverifyReason = "reverify";
    private const string CardField = "card";
    private const string UndoAddToken = "undo_add";

    private readonly CollectionMutationRunner _runner = new(contexts, probe, notifier, faults, time, logger);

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
            int? printCopies = null;
            if (draft.CatalogPrintId is { } printId)
            {
                var counts = await CollectionSql.ReadOwnedPrintCountsAsync(context, ownerId, [printId], ct);
                printCopies = (int)counts.Sum(static count => count.Copies);
            }

            return new Attempt.Commit(group, representative, ids.Length, 0)
            {
                AddedCopyIds = [.. ids.OrderBy(CollectionResizingProductRule.IdText, StringComparer.Ordinal)],
                PrintCopyCount = printCopies,
            };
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

    /// <summary>
    /// Locks the owner's listed copies, then deletes those unedited since their insert. With
    /// nothing to delete the attempt ends in <see cref="CollectionMutationAttempt{TResult}.Done"/>:
    /// it rolls back and no observer is told. Either way event 1740 logs the counts.
    /// </summary>
    public Task<CollectionUndoOutcome> UndoAddAsync(
        Guid owner,
        IReadOnlyCollection<Guid> copyIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(copyIds);

        Guid[] ids = [.. copyIds.Distinct()];
        var answers = new UndoAnswers(logger, ids.Length, _runner.Timestamp(), _runner);
        return _runner.RunAsync(
            owner,
            CollectionMutationKind.Delete,
            UndoAddToken,
            DiagnosticEvents.CollectionBrowserTransport,
            answers,
            async (context, attempt, ct) =>
            {
                var listed = await CollectionSql.LockListedCopiesAsync(context, owner, ids, ct);
                await faults.AtAsync(CollectionFaultPoint.AfterRowsLocked, attempt, ct);

                var untouched = listed.Count(static row => row.Untouched);
                var undone = new CollectionUndoOutcome.Undone(untouched, listed.Count - untouched, ids.Length - listed.Count);
                if (untouched == 0)
                {
                    return new CollectionMutationAttempt<CollectionUndoOutcome>.Done(undone);
                }

                await CollectionSql.DeleteUntouchedCopiesAsync(context, owner, ids, ct);
                await faults.AtAsync(CollectionFaultPoint.AfterDelete, attempt, ct);
                return new CollectionMutationAttempt<CollectionUndoOutcome>.Commit(
                    (_, _) => Task.FromResult<CollectionUndoOutcome>(answers.Logged(undone)));
            },
            cancellationToken);
    }

    private Task<CollectionMutationOutcome> RunAsync(
        Guid ownerId,
        CollectionMutationKind kind,
        string transport,
        string displayLocale,
        Func<CollectionDbContext, int, CancellationToken, Task<Attempt>> body,
        CancellationToken cancellationToken)
    {
        var token = CollectionMutationNotifier.KindToken(kind);
        return _runner.RunAsync(
            ownerId,
            kind,
            token,
            transport,
            new CardAnswers(logger, transport, token),
            async (context, attempt, ct) => await body(context, attempt, ct) switch
            {
                Attempt.Done done => new CollectionMutationAttempt<CollectionMutationOutcome>.Done(done.Outcome),
                Attempt.Retry retry => new CollectionMutationAttempt<CollectionMutationOutcome>.Retry(retry.Reason),
                Attempt.Commit commit => new CollectionMutationAttempt<CollectionMutationOutcome>.Commit(
                    (started, committedToken) => CommittedAsync(commit, transport, token, displayLocale, started, committedToken)),
                _ => throw new InvalidOperationException("Unknown mutation attempt outcome.")
            },
            cancellationToken);
    }

    private async Task<CollectionMutationOutcome> CommittedAsync(
        Attempt.Commit commit,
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
            outcome = new CollectionMutationOutcome.Succeeded(summaries.Summary(group, commit.Id, displayLocale))
            {
                AddedCopyIds = commit.AddedCopyIds,
                PrintCopyCount = commit.PrintCopyCount,
            };
        }
        else
        {
            outcome = new CollectionMutationOutcome.Deleted();
        }

        DiagnosticEvents.CollectionMutationCommitted(
            logger,
            transport,
            token,
            commit.Added,
            commit.Removed,
            groupSize,
            _runner.ElapsedMilliseconds(started));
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

    private DateTime Now() => _runner.Now();

    private static CollectionCardFields Fields(CollectionCardRow copy, int copyCount) =>
        new(copy.CatalogPrintId, copy.Game, copy.Name, copy.SetCode, copy.CollectorNumber, copyCount, copy.Finish, copy.Condition, copy.Notes);

    private static CollectionGroupIdentity Identity(CollectionCardDraft draft) =>
        new(draft.Game, draft.Name, draft.SetCode, draft.CollectorNumber, draft.CatalogPrintId, draft.Finish, draft.Condition, draft.Notes);

    private abstract record Attempt
    {
        private Attempt()
        {
        }

        /// <summary>Roll back and answer <see cref="Outcome"/>.</summary>
        public sealed record Done(CollectionMutationOutcome Outcome) : Attempt;

        /// <summary>Roll back and run the whole mutation again.</summary>
        public sealed record Retry(string Reason) : Attempt;

        /// <summary>
        /// Commit; <see cref="Group"/> is the resulting group, or null after a delete. A create
        /// also carries the copies it inserted and its print's copy count.
        /// </summary>
        public sealed record Commit(CollectionGroupRow? Group, Guid Id, int Added, int Removed) : Attempt
        {
            public IReadOnlyList<Guid> AddedCopyIds { get; init; } = [];

            public int? PrintCopyCount { get; init; }
        }
    }

    /// <summary>
    /// The undo's answers: every ending that reports counts logs event 1740, whether it
    /// committed a delete or rolled back with nothing to remove. A delete cannot trip either
    /// foreign key, so reaching either answer is a defect.
    /// </summary>
    private sealed class UndoAnswers(ILogger logger, int requested, long started, CollectionMutationRunner runner)
        : ICollectionMutationAnswers<CollectionUndoOutcome>
    {
        public CollectionUndoOutcome.Undone Logged(CollectionUndoOutcome.Undone undone)
        {
            DiagnosticEvents.CollectionAddUndone(
                logger,
                requested,
                undone.Removed,
                undone.Changed,
                undone.Missing,
                runner.ElapsedMilliseconds(started));
            return undone;
        }

        public CollectionUndoOutcome Refused(CollectionUndoOutcome result) =>
            result is CollectionUndoOutcome.Undone undone ? Logged(undone) : result;

        public CollectionUndoOutcome PrintReferenceRemoved() =>
            throw new InvalidOperationException("An exact add undo tripped the catalog print foreign key.");

        public CollectionUndoOutcome OwnerRemoved() =>
            throw new InvalidOperationException("An exact add undo tripped the owner foreign key.");

        public CollectionUndoOutcome Conflict() => new CollectionUndoOutcome.Conflict();

        public CollectionUndoOutcome Unavailable(CollectionState state) => new CollectionUndoOutcome.Unavailable(state);
    }

    /// <summary>
    /// The create, update, and delete answers: refusals log events 1711 and 1715, and a removed
    /// print reference logs event 1716 and answers an invalid <c>catalog_print_id</c>.
    /// </summary>
    private sealed class CardAnswers(ILogger logger, string transport, string token)
        : ICollectionMutationAnswers<CollectionMutationOutcome>
    {
        public CollectionMutationOutcome Refused(CollectionMutationOutcome result)
        {
            switch (result)
            {
                case CollectionMutationOutcome.NotFound:
                    DiagnosticEvents.CollectionCardNotFound(logger, transport, token);
                    break;
                case CollectionMutationOutcome.Invalid invalid:
                    DiagnosticEvents.CollectionMutationRejected(logger, transport, token, invalid.Errors.Keys);
                    break;
                case CollectionMutationOutcome.MalformedCard:
                    DiagnosticEvents.CollectionMutationRejected(logger, transport, token, [CardField]);
                    break;
            }

            return result;
        }

        public CollectionMutationOutcome PrintReferenceRemoved()
        {
            DiagnosticEvents.CollectionPrintLockBackstopHit(logger, transport, token);
            return Refused(new CollectionMutationOutcome.Invalid(new Dictionary<string, IReadOnlyList<string>>
            {
                [CollectionFieldNames.CatalogPrintId] = [CollectionChangesetProductRule.UnknownPrint]
            }));
        }

        public CollectionMutationOutcome OwnerRemoved() => Refused(new CollectionMutationOutcome.NotFound());

        public CollectionMutationOutcome Conflict() => new CollectionMutationOutcome.Conflict();

        public CollectionMutationOutcome Unavailable(CollectionState state) => new CollectionMutationOutcome.Unavailable(state);
    }
}
