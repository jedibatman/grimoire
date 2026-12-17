using System.Data.Common;

namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>
/// The print fields a collection copy takes from the catalog when it references a print:
/// its identity and display fields, the finishes it advertises, and its Oracle card.
/// </summary>
public sealed record CatalogPrintReference(
    Guid Id,
    string Name,
    string SetCode,
    string CollectorNumber,
    bool IsNonfoilAvailable,
    bool IsFoilAvailable,
    bool IsEtchedAvailable,
    Guid OracleCardId);

/// <summary>
/// The per-print inputs of collection valuation and the item read: the three USD prices,
/// the advertised finishes, the Oracle card, and the set name.
/// </summary>
public sealed record CatalogPrintValuationInputs(
    Guid Id,
    decimal? PriceUsd,
    decimal? PriceUsdFoil,
    decimal? PriceUsdEtched,
    bool IsNonfoilAvailable,
    bool IsFoilAvailable,
    bool IsEtchedAvailable,
    Guid OracleCardId,
    string SetName);

/// <summary>
/// The labels a ManaBox CSV export writes for a print: its catalog set name and its rarity
/// token as stored, null when the print has none.
/// </summary>
public sealed record CatalogPrintExportLabels(Guid Id, string SetName, string? Rarity);

/// <summary>
/// Catalog print reads for features that reference prints. Callers never join catalog
/// tables themselves.
/// </summary>
public interface ICatalogPrintLookup
{
    /// <summary>
    /// Resolves an MTG Scryfall print on the caller's <paramref name="transaction"/> and
    /// takes <c>FOR KEY SHARE</c> on its row, so a concurrent catalog replacement cannot
    /// delete it before the caller commits. Null when no such print exists.
    /// </summary>
    Task<CatalogPrintReference?> ResolveForReferenceAsync(
        Guid printId,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Resolves an import's prints in a bounded number of set-based queries, independent of
    /// how many identifiers and keys it is given. Only MTG Scryfall prints are candidates. It
    /// takes no locks; callers hold the prints they write through
    /// <see cref="ICatalogImportResolver.LockReferencesAsync"/>. Its queries run on the
    /// caller's <paramref name="transaction"/> at the caller's isolation level, and it gates
    /// on general catalog readiness as deck-list resolution does.
    /// </summary>
    Task<CatalogImportPrintResolution> ResolveForImportAsync(
        IReadOnlyCollection<Guid> printIds,
        IReadOnlyList<CatalogImportPrintKey> keys,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// The valuation inputs of each requested print that exists, keyed by print id. It is
    /// no-tracking and read-only; an empty request answers an empty map without a query.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, CatalogPrintValuationInputs>> GetValuationInputsAsync(
        IReadOnlyCollection<Guid> printIds,
        CancellationToken cancellationToken);

    /// <summary>
    /// The export labels of each requested MTG Scryfall print that exists, keyed by print id,
    /// read on the caller's <paramref name="transaction"/> in one set-based query however many
    /// identifiers it is given. It takes no locks and has no readiness gate; a print it does not
    /// find is absent. An empty request answers an empty map without a query.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, CatalogPrintExportLabels>> GetExportLabelsAsync(
        IReadOnlyCollection<Guid> printIds,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}
