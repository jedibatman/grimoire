namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The prints of requested Oracle cards, for the collection's owned counts. Callers never
/// join catalog tables themselves. It is read-only and takes no lock; an empty request
/// answers an empty map without a query.
/// </summary>
public interface ICollectionCatalogOraclePrints
{
    /// <summary>Every print of each requested Oracle card, keyed by print, valued by its Oracle card.
    /// An unknown identifier contributes nothing.</summary>
    Task<IReadOnlyDictionary<Guid, Guid>> GetPrintOracleCardsAsync(
        IReadOnlyCollection<Guid> oracleCardIds, CancellationToken cancellationToken);
}
