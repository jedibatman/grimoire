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
    public sealed record Succeeded(CollectionCardSummary Card) : CollectionMutationOutcome;

    /// <summary>The group was removed (delete).</summary>
    public sealed record Deleted : CollectionMutationOutcome;

    /// <summary>The addressed copy is absent or another owner's.</summary>
    public sealed record NotFound : CollectionMutationOutcome;

    /// <summary>
    /// An owned copy was addressed but the present <c>card</c> member is <c>null</c> or not
    /// an object: Phoenix's Ecto cast error, <c>400</c> after ownership (design Decision 7).
    /// </summary>
    public sealed record MalformedCard : CollectionMutationOutcome;

    /// <summary>Field errors keyed by snake_case field, each in Phoenix's message order.</summary>
    public sealed record Invalid(IReadOnlyDictionary<string, IReadOnlyList<string>> Errors) : CollectionMutationOutcome;

    /// <summary>A deadlock or re-verification retry ran out (event 1714).</summary>
    public sealed record Conflict : CollectionMutationOutcome;

    /// <summary>The collection gate failed inside the mutation.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionMutationOutcome;
}

/// <summary>
/// The one collection mutation service both transports call (design Decision 3). Callers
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

/// <summary>
/// The Slice 2 mutation service: no copy exists to address, so update and delete are not
/// found, and create answers the collection conflict without writing. Slice 3 replaces it.
/// </summary>
internal sealed class StubCollectionMutationService(ILogger<StubCollectionMutationService> logger) : ICollectionMutationService
{
    public Task<CollectionMutationOutcome> CreateAsync(
        Guid ownerId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken) =>
        Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.Conflict());

    public Task<CollectionMutationOutcome> UpdateAsync(
        Guid ownerId,
        Guid cardId,
        JsonElement card,
        string transport,
        string displayLocale,
        CancellationToken cancellationToken) =>
        NotFound(transport, "update");

    public Task<CollectionMutationOutcome> DeleteAsync(
        Guid ownerId,
        Guid cardId,
        string transport,
        CancellationToken cancellationToken) =>
        NotFound(transport, "delete");

    private Task<CollectionMutationOutcome> NotFound(string transport, string kind)
    {
        TargetDiagnosticEvents.CollectionCardNotFound(logger, transport, kind);
        return Task.FromResult<CollectionMutationOutcome>(new CollectionMutationOutcome.NotFound());
    }
}

/// <summary>
/// Notifies every registered <see cref="ICollectionMutationObserver"/> after a commit. An
/// observer's exception is logged (event 1712) and never reaches the caller, so it cannot
/// fail or undo the mutation. No observer is registered by this change.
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
                TargetDiagnosticEvents.CollectionMutationObserverFailed(logger, KindToken(kind), exception);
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
