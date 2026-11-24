using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;

namespace Grimoire.Server.Features.Decks.Internal.Reporting;

/// <summary>
/// The workspace report over one catalog card read and one owned-copy count read; see
/// <see cref="IDeckReportService"/> for the contract.
/// </summary>
internal sealed class DeckReportService(
    ICatalogDeckCards catalogCards,
    ICollectionOwnedCopyCounts ownedCopyCounts) : IDeckReportService
{
    public async Task<DeckReportResult> BuildAsync(DeckReportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var oracleCardIds = new HashSet<Guid>();
        var printIds = new HashSet<Guid>();
        foreach (var entry in request.Entries)
        {
            oracleCardIds.Add(entry.OracleCardId);
            if (entry.CatalogPrintId is { } printId)
            {
                printIds.Add(printId);
            }
        }

        foreach (var commander in request.Commanders)
        {
            oracleCardIds.Add(commander.OracleCardId);
            if (commander.CatalogPrintId is { } printId)
            {
                printIds.Add(printId);
            }
        }

        var read = await catalogCards.GetAsync(oracleCardIds, printIds, cancellationToken);
        if (read is DeckCatalogCardsResult.Unavailable unavailable)
        {
            return new DeckReportResult.CatalogUnavailable(unavailable.State);
        }

        var available = (DeckCatalogCardsResult.Available)read;

        // A card a catalog refresh removed after the deck read has no report row.
        var entries = request.Entries
            .Where(entry => available.Cards.ContainsKey(entry.OracleCardId))
            .ToList();

        var counts = await ownedCopyCounts.GetOwnedCopyCountsAsync(
            request.OwnerId,
            [.. entries.Select(static entry => entry.OracleCardId).Distinct()],
            cancellationToken);

        var input = new DeckReportInput(
            request.Format,
            entries,
            available.Cards.ToDictionary(static pair => pair.Key, static pair => Facts(pair.Key, pair.Value.Facts)),
            available.Cards
                .Where(static pair => pair.Value.FeaturedPrint is not null)
                .ToDictionary(static pair => pair.Key, static pair => Anchor(pair.Value.FeaturedPrint!)),
            available.Prints.ToDictionary(static pair => pair.Key, static pair => Anchor(pair.Value)),
            // Unavailable is the only other answer: ownership unknown, never zero.
            counts is CollectionOwnedCopyCountsResult.Available owned ? owned.Counts : null);

        return new DeckReportResult.Built(DeckReportCalculator.Build(input), available.Cards, available.Prints);
    }

    private static DeckCardFacts Facts(Guid oracleCardId, DeckCatalogCardFacts facts) =>
        new(
            oracleCardId,
            facts.Name,
            facts.ColorIdentity is { IsDefault: false } colors ? colors : null,
            facts.Cmc,
            facts.Legalities);

    private static DeckPrintAnchor Anchor(DeckCatalogPrint print) => new(print.Id, print.PriceUsd);
}
