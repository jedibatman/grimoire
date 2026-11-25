namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// How a Commander-legal card stream ended: every card was visited, or the catalog state
/// prevented reading it.
/// </summary>
public abstract record CatalogCommanderLegalCardsResult
{
    private CatalogCommanderLegalCardsResult()
    {
    }

    /// <summary>The stream visited <see cref="CardCount"/> cards, in order, and committed nothing.</summary>
    public sealed record Completed(int CardCount) : CatalogCommanderLegalCardsResult;

    /// <summary>The catalog tables cannot be read; <see cref="State"/> is absent or incompatible. Nothing was visited.</summary>
    public sealed record Unavailable(CatalogState State) : CatalogCommanderLegalCardsResult;
}

/// <summary>
/// Every Commander-legal Oracle card, for the catalog coverage report. Callers never join
/// catalog tables themselves.
/// </summary>
public interface ICatalogCommanderLegalCards
{
    /// <summary>
    /// Visits, one at a time, the facts of every Magic Scryfall Oracle card whose stored
    /// Commander legality is <c>legal</c>, ordered by the case-folded name and then the
    /// identifier. Each record is the one <see cref="ICatalogDeckCards"/> returns for the
    /// card except that its <see cref="DeckCatalogCardFacts.Legalities"/> are the stored
    /// legalities, never withheld: the report is about capability support across the
    /// catalog, not about a deck's legality. The whole stream reads in one read-only
    /// <c>REPEATABLE READ</c> transaction, so every visited card comes from one catalog
    /// state. Catalog import readiness does not gate it. An exception thrown by
    /// <paramref name="visit"/> ends the stream and propagates.
    /// </summary>
    Task<CatalogCommanderLegalCardsResult> ReadAsync(
        Func<DeckCatalogCardFacts, CancellationToken, ValueTask> visit,
        CancellationToken cancellationToken);
}
