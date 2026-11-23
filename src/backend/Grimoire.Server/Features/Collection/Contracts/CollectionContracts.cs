namespace Grimoire.Server.Features.Collection.Contracts;

/// <summary>Identifies the collection feature's explicit public composition boundary.</summary>
public static class CollectionFeature;

/// <summary>The three collection mutations an observer hears about.</summary>
public enum CollectionMutationKind
{
    Create,
    Update,
    Delete
}

/// <summary>
/// Called after a collection mutation commits, with the owner and the mutation kind
/// (migrate-collection design Decision 3). An observer's exception is logged and never
/// fails or undoes the mutation. No subscriber is registered by this change.
/// </summary>
public interface ICollectionMutationObserver
{
    Task OnCommittedAsync(Guid ownerId, CollectionMutationKind kind, CancellationToken cancellationToken);
}

/// <summary>
/// One grouped collection summary for other features: the representative copy id, the
/// eight grouping fields, the copy count, and the valuation. It carries no display string.
/// </summary>
public sealed record CollectionGroup(
    Guid Id,
    Guid? CatalogPrintId,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string Finish,
    string Condition,
    string? Notes,
    int CopyCount,
    decimal? UnitPriceUsd,
    decimal? EstimatedValueUsd,
    string ValuationStatus);

/// <summary>
/// The owner's collection aggregates, with Phoenix's names: the total of priced estimates,
/// the copy and group counts, and the groups by valuation status.
/// </summary>
public sealed record CollectionAggregates(
    decimal TotalValueUsd,
    int TotalCopies,
    int UniqueCards,
    int PricedGroups,
    int MissingFinishGroups,
    int MissingPriceGroups)
{
    public static CollectionAggregates Empty { get; } = new(0m, 0, 0, 0, 0, 0);
}

/// <summary>An owner's grouped collection, or the reason it cannot be read.</summary>
public abstract record CollectionReadResult
{
    private CollectionReadResult()
    {
    }

    /// <summary>The groups in the default order and their aggregates.</summary>
    public sealed record Available(IReadOnlyList<CollectionGroup> Groups, CollectionAggregates Aggregates) : CollectionReadResult;

    /// <summary>The collection gate failed; <see cref="State"/> is absent or incompatible.</summary>
    public sealed record Unavailable(CollectionState State) : CollectionReadResult;
}

/// <summary>
/// An owner's grouped summaries and aggregates, for migrate-analytics (design Decision 3).
/// The caller passes its own current user's id; the contract trusts it and is never
/// exposed on a transport.
/// </summary>
public interface ICollectionReader
{
    Task<CollectionReadResult> ReadAsync(Guid ownerId, CancellationToken cancellationToken);
}

/// <summary>Owned copy counts by Oracle card, or the collection state that prevents them.</summary>
public abstract record CollectionOwnedCopyCountsResult
{
    private CollectionOwnedCopyCountsResult()
    {
    }

    /// <summary>Each requested Oracle card id mapped to the owner's copy count, <c>0</c> when none.</summary>
    public sealed record Available(IReadOnlyDictionary<Guid, int> Counts) : CollectionOwnedCopyCountsResult;

    /// <summary>
    /// The collection gate failed; <see cref="State"/> is absent or incompatible. Callers
    /// show ownership as unknown, never as zero.
    /// </summary>
    public sealed record Unavailable(CollectionState State) : CollectionOwnedCopyCountsResult;
}

/// <summary>
/// Owned copy counts for migrate-decks-and-import (design Decision 3), counted as
/// Phoenix's <c>load_owned_quantities_by_oracle_id</c> does: every copy of the owner whose
/// print belongs to the Oracle card, whatever its finish, condition, or notes. Print-less
/// copies count for nothing. An empty request answers an empty
/// <see cref="CollectionOwnedCopyCountsResult.Available"/> map without a query.
/// </summary>
public interface ICollectionOwnedCopyCounts
{
    Task<CollectionOwnedCopyCountsResult> GetOwnedCopyCountsAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> oracleCardIds,
        CancellationToken cancellationToken);
}
