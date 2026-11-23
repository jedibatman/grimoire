using Grimoire.Server.Features.Decks.Internal.Construction;

namespace Grimoire.Server.Features.Decks.Internal.Reporting;

/// <summary>
/// The card facts the workspace report reads for one Oracle card (Phoenix's
/// <c>CardPresentation.color_identity/1</c>, <c>CardPresentation.mana_value/1</c>, and the
/// payload's <c>legalities</c> map), as the catalog stores them, before the report
/// normalizes them. Slice 3 fills it from <c>ICatalogDeckCards</c>.
/// </summary>
internal sealed record DeckCardFacts(
    Guid OracleCardId,
    string Name,
    IReadOnlyList<string>? ColorIdentity,
    decimal? ManaValue,
    IReadOnlyDictionary<string, string>? Legalities);

/// <summary>A print that can anchor an entry's price: the print and its USD price, if any.</summary>
internal sealed record DeckPrintAnchor(Guid PrintId, decimal? PriceUsd);

/// <summary>One deck entry as the report reads it (entries only; commanders carry no quantity).</summary>
internal sealed record DeckReportEntry(
    Guid Id,
    DeckSection Section,
    Guid OracleCardId,
    Guid? CatalogPrintId,
    int Quantity,
    DateTimeOffset? InsertedAt);

/// <summary>
/// Everything <c>Decks.Report.build/2</c> reads: the deck format (Phoenix's snake_case
/// value), its entries, card facts by Oracle card, the featured-print anchor by Oracle card,
/// exact-print anchors by print, and owned copies by Oracle card, which is null when
/// ownership is unknown (migrate-decks-and-import design Decision 10).
/// </summary>
internal sealed record DeckReportInput(
    string Format,
    IReadOnlyList<DeckReportEntry> Entries,
    IReadOnlyDictionary<Guid, DeckCardFacts> Cards,
    IReadOnlyDictionary<Guid, DeckPrintAnchor> FeaturedPrints,
    IReadOnlyDictionary<Guid, DeckPrintAnchor> ExactPrints,
    IReadOnlyDictionary<Guid, int>? OwnedCopies);
