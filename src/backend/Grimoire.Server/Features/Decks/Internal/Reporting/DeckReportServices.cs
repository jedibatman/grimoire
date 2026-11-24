using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Decks.Internal.Reporting;

/// <summary>A card the workspace shows outside the report: a commander's Oracle card and exact print.</summary>
internal sealed record DeckCardReference(Guid OracleCardId, Guid? CatalogPrintId);

/// <summary>What one workspace report reads.</summary>
/// <param name="OwnerId">The deck's owner, whose collection copies count as owned.</param>
/// <param name="Format">The deck's stored format token.</param>
/// <param name="Entries">The deck's entries, each with its <c>inserted_at</c>; the only rows the report counts.</param>
/// <param name="Commanders">
/// The deck's commanders, read for presentation only and never counted, so the workspace's
/// one catalog card read covers them.
/// </param>
internal sealed record DeckReportRequest(
    Guid OwnerId,
    string Format,
    IReadOnlyList<DeckReportEntry> Entries,
    IReadOnlyList<DeckCardReference> Commanders);

/// <summary>The report and the catalog cards it was built from, or the catalog state that prevented it.</summary>
internal abstract record DeckReportResult
{
    private DeckReportResult()
    {
    }

    /// <summary>
    /// The report, and the <see cref="DeckCatalogCardsResult.Available"/> maps it was built
    /// from, which the workspace uses for every entry's and commander's presentation.
    /// </summary>
    public sealed record Built(
        DeckReport Report,
        IReadOnlyDictionary<Guid, DeckCatalogCard> Cards,
        IReadOnlyDictionary<Guid, DeckCatalogPrint> Prints) : DeckReportResult;

    /// <summary>
    /// <see cref="ICatalogDeckCards"/> answered unavailable; <see cref="State"/> is absent or
    /// incompatible. No report is built and the collection is not read.
    /// </summary>
    public sealed record CatalogUnavailable(CatalogState State) : DeckReportResult;
}

/// <summary>
/// Builds the workspace report. It reads, in this order, <see cref="ICatalogDeckCards"/> once
/// for every entry's and commander's Oracle card and every exact print among them, then
/// <see cref="Collection.Contracts.ICollectionOwnedCopyCounts"/> once for the entries' Oracle
/// cards and the request's owner, and runs <see cref="DeckReportCalculator.Build"/> unchanged.
/// It maps each card's facts onto <see cref="DeckCardFacts"/> (color identity, mana value from
/// the stored <c>cmc</c>, and legalities, an empty map when Catalog withholds them), each
/// card's featured print and each exact print onto a <see cref="DeckPrintAnchor"/> with its
/// USD price, and owned counts onto <see cref="DeckReportInput.OwnedCopies"/>, which is null
/// only when the collection answers
/// <see cref="Collection.Contracts.CollectionOwnedCopyCountsResult.Unavailable"/>. It reads no
/// deck table and takes no lock; the caller has passed the deck availability gate and owns
/// the deck.
/// </summary>
internal interface IDeckReportService
{
    Task<DeckReportResult> BuildAsync(DeckReportRequest request, CancellationToken cancellationToken);
}
