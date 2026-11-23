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
/// The one collection read service both transports call (design Decision 3). Callers have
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
/// The Slice 2 read service: no grouped read exists yet, so every list is empty with zero
/// aggregates and missing pricing, and every item is not found. Slice 3 replaces it.
/// </summary>
internal sealed class StubCollectionReadService : ICollectionReadService
{
    private static readonly CollectionStatsRepresentation EmptyStats = new(0m, null, 0, 0, 0, 0, 0);

    public Task<CollectionListResult> ListAsync(
        Guid ownerId,
        CollectionSort sort,
        string displayLocale,
        CancellationToken cancellationToken) =>
        Task.FromResult(new CollectionListResult(
            [],
            new CollectionListMeta(
                sort,
                EmptyStats,
                new CollectionPricingRepresentation(CollectionPricingStatus.Missing, null, null))));

    public Task<CollectionItemResult?> GetAsync(
        Guid ownerId,
        Guid cardId,
        string displayLocale,
        CancellationToken cancellationToken) =>
        Task.FromResult<CollectionItemResult?>(null);
}

/// <summary>
/// The Slice 2 <see cref="ICollectionReader"/>: <see cref="CollectionReadResult.Unavailable"/>
/// when the collection gate fails, otherwise an empty collection. Slice 3 replaces it.
/// </summary>
internal sealed class StubCollectionReader(ICollectionStateProbe probe) : ICollectionReader
{
    public async Task<CollectionReadResult> ReadAsync(Guid ownerId, CancellationToken cancellationToken)
    {
        var state = await probe.ObserveAsync(cancellationToken);
        return state.IsAvailable
            ? new CollectionReadResult.Available([], CollectionAggregates.Empty)
            : new CollectionReadResult.Unavailable(state.State);
    }
}

/// <summary>
/// The Slice 2 <see cref="ICollectionOwnedCopyCounts"/>: an empty request answers an empty
/// map without a query; otherwise <see cref="CollectionOwnedCopyCountsResult.Unavailable"/>
/// when the collection gate fails, or zero for every requested id. Slice 3 replaces it.
/// </summary>
internal sealed class StubCollectionOwnedCopyCounts(ICollectionStateProbe probe) : ICollectionOwnedCopyCounts
{
    public async Task<CollectionOwnedCopyCountsResult> GetOwnedCopyCountsAsync(
        Guid ownerId,
        IReadOnlyCollection<Guid> oracleCardIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(oracleCardIds);
        if (oracleCardIds.Count == 0)
        {
            return new CollectionOwnedCopyCountsResult.Available(new Dictionary<Guid, int>());
        }

        var state = await probe.ObserveAsync(cancellationToken);
        return state.IsAvailable
            ? new CollectionOwnedCopyCountsResult.Available(
                oracleCardIds.Distinct().ToDictionary(static id => id, static _ => 0))
            : new CollectionOwnedCopyCountsResult.Unavailable(state.State);
    }
}
