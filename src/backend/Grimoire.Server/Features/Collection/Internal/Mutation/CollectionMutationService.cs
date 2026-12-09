using System.Text.Json;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Collection.Internal.Mutation;

/// <summary>The outcome of one collection mutation, which each transport maps to its own answer.</summary>
internal abstract record CollectionMutationOutcome
{
    private CollectionMutationOutcome()
    {
    }

    /// <summary>The resulting group (create and update).</summary>
    public sealed record Succeeded(CollectionCardSummary Card) : CollectionMutationOutcome
    {
        /// <summary>The copies a create inserted, in ordinal text order; empty for an update.</summary>
        public IReadOnlyList<Guid> AddedCopyIds { get; init; } = [];

        /// <summary>The owner's copies of the group's print after a create; null otherwise.</summary>
        public int? PrintCopyCount { get; init; }
    }

    /// <summary>The group was removed (delete).</summary>
    public sealed record Deleted : CollectionMutationOutcome;

    /// <summary>The addressed copy is absent or another owner's.</summary>
    public sealed record NotFound : CollectionMutationOutcome;

    /// <summary>
    /// An owned copy was addressed but the present <c>card</c> member is <c>null</c> or not
    /// an object: a cast error, <c>400</c> after ownership.
    /// </summary>
    public sealed record MalformedCard : CollectionMutationOutcome;

    /// <summary>Field errors keyed by snake_case field, each field's newest message first.</summary>
    public sealed record Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> Errors) : CollectionMutationOutcome;

    /// <summary>A deadlock or re-verification retry ran out (event 1714).</summary>
    public sealed record Conflict : CollectionMutationOutcome;

    /// <summary>The collection gate failed inside the mutation.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionMutationOutcome;
}

/// <summary>
/// The one collection mutation service both transports call. Callers
/// have already passed the collection gate, the body envelope, and the identifier checks;
/// the service decides ownership, then (on update) the <c>card</c> member's type, then
/// validation. The owner is always the caller's own user id.
/// </summary>
internal interface ICollectionMutationService
{
    /// <param name="card">The <c>card</c> member, already known to be a JSON object.</param>
    Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <param name="card">The present <c>card</c> member, of any JSON type.</param>
    Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken);

    Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken);
}

/// <summary>How an exact add undo ends, which the browser transport maps to its answer.</summary>
internal abstract record CollectionUndoOutcome
{
    private CollectionUndoOutcome()
    {
    }

    /// <summary>
    /// The listed copies, each counted once: <paramref name="Removed"/> deleted now,
    /// <paramref name="Changed"/> the caller's copies edited since their insert and kept, and
    /// <paramref name="Missing"/> naming no copy of the caller.
    /// </summary>
    public sealed record Undone(int Removed, int Changed, int Missing) : CollectionUndoOutcome;

    /// <summary>A deadlock retry ran out (event 1714).</summary>
    public sealed record Conflict : CollectionUndoOutcome;

    /// <summary>The collection gate failed inside the undo.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionUndoOutcome;
}

/// <summary>
/// Exact add undo: as one collection mutation under the owner's lock, deletes each listed copy
/// that belongs to the owner and has not been edited since its insert
/// (<c>updated_at = inserted_at</c>), keeps and counts the edited ones, and counts every other
/// identifier, another owner's included, as missing. The owner is always the caller's own
/// user id.
/// </summary>
internal interface ICollectionAddUndo
{
    Task<CollectionUndoOutcome> UndoAddAsync(
        Guid owner,
        IReadOnlyCollection<Guid> copyIds,
        CancellationToken cancellationToken);
}

/// <summary>
/// Notifies every registered <see cref="ICollectionMutationObserver"/> after a commit. An
/// observer's exception is logged (event 1712) and never reaches the caller, so it cannot
/// fail or undo the mutation. Analytics registers the snapshot capture observer.
/// </summary>
internal sealed class CollectionMutationNotifier(
    IEnumerable<ICollectionMutationObserver> observers,
    ILogger<CollectionMutationNotifier> logger)
{
    public async Task NotifyAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken)
    {
        foreach (var observer in observers)
        {
            try
            {
                await observer.OnCommittedAsync(ownerId, kind, cancellationToken);
            }
            catch (Exception exception)
            {
                DiagnosticEvents.CollectionMutationObserverFailed(logger, KindToken(kind), exception);
            }
        }
    }

    public static string KindToken(CollectionMutationKind kind) => kind switch
    {
        CollectionMutationKind.Create => "create",
        CollectionMutationKind.Update => "update",
        CollectionMutationKind.Delete => "delete",
        _ => "unknown"
    };
}
