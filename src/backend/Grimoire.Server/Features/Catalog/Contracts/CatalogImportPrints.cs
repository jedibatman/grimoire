namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// One import row's set-and-collector key and the card name the matched print must carry.
/// Values are passed as the row gives them; resolution normalizes them.
/// </summary>
/// <param name="SetCode">The row's set code.</param>
/// <param name="CollectorNumber">The row's collector number.</param>
/// <param name="Name">The row's card name.</param>
public sealed record CatalogImportPrintKey(string SetCode, string CollectorNumber, string Name);

/// <summary>One print a key matched by set code and collector number.</summary>
/// <param name="Print">The matched print.</param>
/// <param name="NameMatches">
/// True when the print's Oracle card name or one of its face names equals the key's name,
/// compared as deck-list resolution compares names.
/// </param>
public sealed record CatalogImportKeyMatch(CatalogPrintReference Print, bool NameMatches);

/// <summary>A set-based import resolution, or the catalog not ready to resolve any row.</summary>
public abstract record CatalogImportPrintResolution
{
    private CatalogImportPrintResolution()
    {
    }

    /// <summary>
    /// The requested prints the catalog holds, keyed by identifier, and for each requested key,
    /// in request order, every print with that set code and collector number, ordered by
    /// identifier.
    /// </summary>
    public sealed record Resolved(
        IReadOnlyDictionary<Guid, CatalogPrintReference> PrintsById,
        IReadOnlyList<IReadOnlyList<CatalogImportKeyMatch>> KeyMatches) : CatalogImportPrintResolution;

    /// <summary>
    /// The catalog is not available or not generally ready (no completed import with at least
    /// one set), so no row resolves.
    /// </summary>
    public sealed record CatalogNotSynced : CatalogImportPrintResolution;
}
