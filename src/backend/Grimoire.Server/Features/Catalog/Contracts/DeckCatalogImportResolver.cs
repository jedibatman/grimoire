using System.Data.Common;

namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>One parsed deck-list row to resolve.</summary>
/// <param name="Name">The card name as the list gives it.</param>
/// <param name="SetCode">The print hint's set code, if any.</param>
/// <param name="CollectorNumber">The print hint's collector number, if any.</param>
public sealed record DeckCatalogImportRow(string Name, string? SetCode, string? CollectorNumber);

/// <summary>How one row resolved.</summary>
public enum DeckCatalogResolutionStatus
{
    /// <summary>Exactly one nonspecial Oracle card matched.</summary>
    Resolved,

    /// <summary>No nonspecial Oracle card matched, or the print hint's card has another name.</summary>
    Unresolved,

    /// <summary>More than one Oracle card matched; the candidates list them.</summary>
    Ambiguous
}

/// <summary>An Oracle card a row resolved to, or one candidate of an ambiguous row.</summary>
public sealed record DeckCatalogOracleCard(Guid Id, string Name);

/// <summary>One row's resolution, in the position of its input row.</summary>
/// <param name="Status">How the row resolved.</param>
/// <param name="MatchedByPrintHint">
/// True when the row carried a complete print hint (both a set code and a collector
/// number), so it was resolved by that hint; false when it was resolved by name.
/// </param>
/// <param name="OracleCard">The resolved Oracle card, or null unless <see cref="DeckCatalogResolutionStatus.Resolved"/>.</param>
/// <param name="CatalogPrintId">
/// The chosen print for a row resolved by its print hint, or null. Among the hint's prints
/// of the one Oracle card, the chosen print sorts first by set code, the natural-sort key
/// of the collector number, and identifier.
/// </param>
/// <param name="Candidates">The candidates of an ambiguous row, ordered by name and then identifier; otherwise empty.</param>
/// <param name="Warnings">Warning tokens from <see cref="DeckCatalogResolutionWarnings"/>.</param>
public sealed record DeckCatalogRowResolution(
    DeckCatalogResolutionStatus Status,
    bool MatchedByPrintHint,
    DeckCatalogOracleCard? OracleCard,
    Guid? CatalogPrintId,
    IReadOnlyList<DeckCatalogOracleCard> Candidates,
    IReadOnlyList<string> Warnings);

/// <summary>The warning tokens a row resolution can carry.</summary>
public static class DeckCatalogResolutionWarnings
{
    /// <summary>More than one print of the resolved Oracle card matched the print hint.</summary>
    public const string MultiplePrintsSameOracle = "multiple_prints_same_oracle";
}

/// <summary>Every row's resolution, or the catalog not ready to resolve any.</summary>
public abstract record DeckCatalogResolutionResult
{
    private DeckCatalogResolutionResult()
    {
    }

    /// <summary>One resolution per input row, in input order.</summary>
    public sealed record Resolved(IReadOnlyList<DeckCatalogRowResolution> Rows) : DeckCatalogResolutionResult;

    /// <summary>
    /// The catalog is not available or not generally ready, so no row resolves. Commander
    /// readiness never gates resolution.
    /// </summary>
    public sealed record CatalogNotSynced : DeckCatalogResolutionResult;
}

/// <summary>The referenced rows a lock request found missing.</summary>
/// <param name="MissingOracleCardIds">Requested Oracle cards the catalog no longer has.</param>
/// <param name="MissingPrintIds">Requested prints the catalog no longer has.</param>
public sealed record DeckCatalogReferenceLocks(
    IReadOnlySet<Guid> MissingOracleCardIds,
    IReadOnlySet<Guid> MissingPrintIds)
{
    /// <summary>True when every requested row exists and is now locked.</summary>
    public bool AllPresent => MissingOracleCardIds.Count == 0 && MissingPrintIds.Count == 0;
}

/// <summary>
/// Exact local catalog resolution of deck-list rows, and the catalog locks a deck mutation
/// takes before writing rows that reference catalog cards. No fuzzy or first-result
/// matching: a row resolves by exact Oracle-card name, exact face name, or a complete print
/// hint whose card also has the row's name, among nonspecial cards only. Names compare
/// case-insensitively with whitespace collapsed and spaced <c>/</c> or <c>//</c> separators
/// treated alike; set codes compare uppercased and collector numbers lowercased.
/// </summary>
public interface ICatalogImportResolver
{
    /// <summary>
    /// Resolves every row with set-based queries, not one query set per row, and with the
    /// same outcome as resolving each row alone. It only reads. Its resolution queries run on
    /// the caller's <paramref name="transaction"/> at the caller's isolation level and open no
    /// connection, so a preview's deck read, fingerprint, and resolution see one snapshot, and
    /// an apply or create-with-import resolves inside its own transaction. The readiness gate
    /// uses the shared catalog readiness observation.
    /// </summary>
    Task<DeckCatalogResolutionResult> ResolveAsync(
        IReadOnlyList<DeckCatalogImportRow> rows,
        DbTransaction transaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// The apply overload: on the caller's <paramref name="transaction"/>, takes
    /// <c>FOR KEY SHARE</c> on every requested Oracle card row and then every requested
    /// print row, each in ascending identifier order as PostgreSQL orders them, so a
    /// concurrent catalog replacement cannot delete a referenced row before the caller
    /// commits. The caller passes every Oracle card and print its mutation will reference
    /// or the deck already references, after it has locked the deck row.
    /// </summary>
    Task<DeckCatalogReferenceLocks> LockReferencesAsync(
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        DbTransaction transaction,
        CancellationToken cancellationToken);
}
