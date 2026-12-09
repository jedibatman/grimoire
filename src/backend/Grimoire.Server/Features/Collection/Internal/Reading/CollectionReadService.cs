using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;

namespace Grimoire.Server.Features.Collection.Internal.Reading;

/// <summary>The browser list: the groups in the requested order and the list <c>meta</c>.</summary>
internal sealed record CollectionListResult(
    IReadOnlyList<CollectionCardSummary> Cards,
    CollectionListMeta Meta);

/// <summary>One group under the requested copy id, and its print for the browser.</summary>
internal sealed record CollectionItemResult(
    CollectionCardSummary Card,
    CollectionPrintRepresentation? Print);

/// <summary>
/// The one collection read service both transports call. Callers have
/// already passed the collection gate. The owner is always the caller's own user id.
/// </summary>
internal interface ICollectionReadService
{
    Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken);

    /// <summary>The group of <paramref name="cardId"/>, or null when it is absent or another owner's.</summary>
    Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken);
}

/// <summary>
/// The browser list narrowed by search text. Callers have already passed the collection gate
/// and bound a non-blank, trimmed query; the owner is always the caller's own user id.
/// </summary>
internal interface ICollectionSearchReads
{
    /// <summary>
    /// The groups whose card name, set code, or notes contain <paramref name="query"/>, both
    /// sides lower-cased by the invariant culture and compared ordinally, in the requested
    /// order; the <c>meta</c> describes the whole collection, as <see cref="ICollectionReadService.ListAsync"/> does.
    /// </summary>
    Task<CollectionListResult> SearchAsync(
        Guid owner, CollectionSort sort, string query, string displayLocale, CancellationToken cancellationToken);
}

/// <summary>The owner's copies per requested Oracle card and per print of it.</summary>
internal interface ICollectionOwnedCountReads
{
    Task<CollectionOwnedCountsResult> GetOwnedCountsAsync(
        Guid owner, IReadOnlyList<Guid> oracleCardIds, CancellationToken cancellationToken);
}

/// <summary>Owned counts, or the collection-unavailable outcome with its state.</summary>
internal abstract record CollectionOwnedCountsResult
{
    private CollectionOwnedCountsResult()
    {
    }

    /// <summary>One entry per distinct requested identifier, in request order.</summary>
    public sealed record Counted(IReadOnlyList<CollectionOwnedCountEntry> Entries) : CollectionOwnedCountsResult;

    public sealed record Unavailable(CollectionState State) : CollectionOwnedCountsResult;
}
