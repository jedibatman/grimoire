using System.Collections.Immutable;

namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The raw catalog values of one Oracle card that deck validation and the deck report read.
/// Its members mirror the rules library's card-facts record member for member, by name and
/// type, so the consumer's mapping onto that record is total; a member added there is added
/// here. Catalog supplies the values as stored and derives nothing except the withheld
/// legality map described on <see cref="Legalities"/> and the color identity encoding
/// described on <see cref="ColorIdentity"/>.
/// </summary>
public sealed record DeckCatalogCardFacts
{
    /// <summary>The Oracle card identifier, formatted as a lowercase hyphenated GUID.</summary>
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    public ImmutableArray<string>? FaceNames { get; init; }

    public string? Layout { get; init; }

    public string? OracleText { get; init; }

    public string? Power { get; init; }

    public string? Toughness { get; init; }

    public string? Loyalty { get; init; }

    public string? Defense { get; init; }

    public ImmutableArray<string>? Keywords { get; init; }

    /// <summary>
    /// The stored <c>color_identity</c>: an empty list when the payload has no such key, null
    /// when the key holds JSON <c>null</c> or a non-array, and otherwise every element in
    /// order, with a non-string element kept as its raw JSON text (so <c>[1]</c> is not
    /// <c>[]</c>). The deck report reads an empty list as colorless and a null or
    /// no-known-color list as color-unavailable; validation keeps only the known colors.
    /// </summary>
    public ImmutableArray<string>? ColorIdentity { get; init; }

    /// <summary>
    /// Format legalities by format key, as stored. The map is empty, never null, while the
    /// catalog has not caught up with the card: no gameplay print is released yet, or the
    /// catalog data date is known and falls on or before the UTC day its earliest dated
    /// released gameplay print came out.
    /// </summary>
    public ImmutableSortedDictionary<string, string>? Legalities { get; init; }

    /// <summary>The stored mana value.</summary>
    public decimal? Cmc { get; init; }

    /// <summary>The single face's name when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadName { get; init; }

    /// <summary>The single face's mana cost when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadManaCost { get; init; }

    /// <summary>The single face's type line when <see cref="CardFaces"/> is null or empty, and each face's fallback.</summary>
    public string? PayloadTypeLine { get; init; }

    public ImmutableArray<DeckCatalogCardFace>? CardFaces { get; init; }
}

/// <summary>One face of a multi-face catalog card, mirroring the rules library's face record.</summary>
public sealed record DeckCatalogCardFace
{
    public string? Name { get; init; }

    public string? ManaCost { get; init; }

    public string? TypeLine { get; init; }

    public string? OracleText { get; init; }
}

/// <summary>A print as a deck shows it: its identity, display fields, image links, and USD price anchor.</summary>
/// <param name="Id">The print identifier.</param>
/// <param name="OracleCardId">The print's Oracle card.</param>
/// <param name="SetCode">The set code, as stored.</param>
/// <param name="SetName">The set name.</param>
/// <param name="CollectorNumber">The collector number.</param>
/// <param name="Rarity">The rarity token, if any.</param>
/// <param name="IconSvgUri">The set icon link, if any.</param>
/// <param name="ImageUri">The print's stored image link, if any.</param>
/// <param name="PriceUsd">The nonfoil USD price, the deck report's price anchor, if any.</param>
public sealed record DeckCatalogPrint(
    Guid Id,
    Guid OracleCardId,
    string SetCode,
    string SetName,
    string CollectorNumber,
    string? Rarity,
    string? IconSvgUri,
    string? ImageUri,
    decimal? PriceUsd);

/// <summary>One Oracle card for a deck: its facts and its featured print.</summary>
/// <param name="Facts">The card's facts.</param>
/// <param name="FeaturedPrint">The card's featured print, or null when it has none.</param>
public sealed record DeckCatalogCard(DeckCatalogCardFacts Facts, DeckCatalogPrint? FeaturedPrint);

/// <summary>The requested cards and prints, or the catalog state that prevents reading them.</summary>
public abstract record DeckCatalogCardsResult
{
    private DeckCatalogCardsResult()
    {
    }

    /// <summary>
    /// Each requested Oracle card and print that exists, keyed by identifier. An
    /// identifier the catalog no longer has is absent from its map.
    /// </summary>
    public sealed record Available(
        IReadOnlyDictionary<Guid, DeckCatalogCard> Cards,
        IReadOnlyDictionary<Guid, DeckCatalogPrint> Prints) : DeckCatalogCardsResult;

    /// <summary>The catalog tables cannot be read; <see cref="State"/> is absent or incompatible.</summary>
    public sealed record Unavailable(CatalogState State) : DeckCatalogCardsResult;
}

/// <summary>
/// Card facts and display prints for decks. Callers never join catalog tables themselves.
/// It reads in one read-only <c>REPEATABLE READ</c> transaction, catalog data date first, so
/// the legalities it withholds and the facts it returns come from one catalog state.
/// Catalog import readiness does not gate it. An empty request answers empty maps without
/// a query.
/// </summary>
public interface ICatalogDeckCards
{
    /// <summary>
    /// The facts and featured print of each requested Oracle card, and each requested
    /// print (an entry's or commander's exact print preference).
    /// </summary>
    Task<DeckCatalogCardsResult> GetAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken);
}
