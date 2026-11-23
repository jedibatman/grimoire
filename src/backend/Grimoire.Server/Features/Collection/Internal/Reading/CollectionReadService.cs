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
