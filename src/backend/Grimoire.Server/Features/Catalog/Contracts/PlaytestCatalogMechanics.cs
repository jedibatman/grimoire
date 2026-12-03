namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>One capability of the embedded capability taxonomy.</summary>
/// <param name="Id">The capability identifier, such as <c>cap.trample</c>.</param>
/// <param name="Present">Whether the engine implements it: the taxonomy's <c>present</c> flag.</param>
/// <param name="Rules">Its rule anchors: rule numbers only, in the taxonomy's order.</param>
public sealed record CatalogCapabilityPresence(string Id, bool Present, IReadOnlyList<string> Rules);

/// <summary>The Commander-legal cards holding a keyword of one set, and how many are covered.</summary>
/// <param name="Covered">Those counted as covered: granted by the card's own support decision.</param>
/// <param name="Total">
/// Distinct Oracle cards legal or restricted in Commander whose stored keyword list holds a keyword
/// equal to any name of the set.
/// </param>
public sealed record CatalogKeywordCoverage(int Covered, int Total);

/// <summary>Keyword coverage for every requested set, or the reason it is unavailable.</summary>
public abstract record CatalogKeywordCoverageResult
{
    private CatalogKeywordCoverageResult()
    {
    }

    /// <summary>One coverage per requested set, in request order.</summary>
    public sealed record Available(IReadOnlyList<CatalogKeywordCoverage> Sets) : CatalogKeywordCoverageResult;

    /// <summary>
    /// Card rules support cannot be counted. <paramref name="Reason"/> is a fixed token: the
    /// catalog's readiness reason, <c>catalog_privilege_denied</c>, a support manifest reason, or
    /// <c>snapshot_failed</c>.
    /// </summary>
    public sealed record Unavailable(string Reason) : CatalogKeywordCoverageResult;
}

/// <summary>One concept of a keyword-filtered catalog browse.</summary>
/// <param name="Id">The Oracle card identifier.</param>
/// <param name="Name">The Oracle card name.</param>
/// <param name="TypeLine">The type line, when the card has one.</param>
/// <param name="ManaCost">The mana cost, when the card has one.</param>
/// <param name="ThumbnailUri">The display print's thumbnail image address, as the catalog list shows it.</param>
public sealed record CatalogKeywordCard(Guid Id, string Name, string? TypeLine, string? ManaCost, string? ThumbnailUri);

/// <summary>A keyword-filtered browse's total and first concepts, or the catalog state that prevents it.</summary>
public abstract record CatalogKeywordCardsResult
{
    private CatalogKeywordCardsResult()
    {
    }

    /// <summary>
    /// The catalog is available: the browse's <paramref name="Total"/> concepts and its first
    /// <paramref name="Cards"/>, in browse order.
    /// </summary>
    public sealed record Available(int Total, IReadOnlyList<CatalogKeywordCard> Cards) : CatalogKeywordCardsResult;

    /// <summary>The catalog is <paramref name="State"/>: absent, incompatible, or not ready. Nothing was read.</summary>
    public sealed record Unavailable(CatalogState State) : CatalogKeywordCardsResult;
}

/// <summary>
/// Engine support data and catalog examples for the mechanic glossary (add-mechanic-glossary
/// design Decision 7). Keyword equality throughout: two names are equal when, after both are
/// lowercased with <see cref="string.ToLowerInvariant"/>, they are ordinally equal. Callers never
/// join catalog tables themselves.
/// </summary>
public interface ICatalogMechanicSupport
{
    /// <summary>The largest <c>limit</c> <see cref="KeywordCardsAsync"/> accepts.</summary>
    const int MaximumKeywordCards = 24;

    /// <summary>
    /// Every capability of the taxonomy embedded in the server, in taxonomy order. It never
    /// changes within a process.
    /// </summary>
    IReadOnlyList<CatalogCapabilityPresence> CapabilityPresence();

    /// <summary>
    /// For each set of catalog keyword names, in order, its Commander coverage from the current
    /// card rules support snapshot. A set counts as a union, so a card holding two of its names
    /// counts once. Catalog readiness is checked first: a catalog that is absent, incompatible, or
    /// not ready answers unavailable without reading. With no snapshot for the current import it
    /// awaits the one shared build; cancelling stops the wait, not the build. A remembered build
    /// failure, an unavailable support manifest, or a privilege failure answers unavailable.
    /// </summary>
    Task<CatalogKeywordCoverageResult> KeywordCoverageAsync(
        IReadOnlyList<IReadOnlyCollection<string>> keywordSets,
        CancellationToken cancellationToken);

    /// <summary>
    /// The catalog list's browse filtered only by <paramref name="keywords"/> (trimmed, blanks
    /// dropped): its total and first concepts, up to <paramref name="limit"/> (1 to
    /// <see cref="MaximumKeywordCards"/>), in browse order, with the list's display-print rules.
    /// Catalog readiness is checked first, and a catalog that is not available is answered with its
    /// state without reading a catalog table. No keyword left after trimming answers no concepts.
    /// </summary>
    Task<CatalogKeywordCardsResult> KeywordCardsAsync(
        IReadOnlyCollection<string> keywords,
        int limit,
        CancellationToken cancellationToken);
}
