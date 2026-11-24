using Grimoire.Server.Features.Catalog.Internal.Persistence;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// The fixed audit values every MTG import writes. They are the shared <see
/// cref="CatalogAuditValues"/>, named here for the ingestion code.
/// </summary>
internal static class CatalogImportConstants
{
    public const string Game = CatalogAuditValues.Game;
    public const string Provider = CatalogAuditValues.Provider;
    public const string DatasetType = CatalogAuditValues.DatasetType;

    /// <summary><c>@full_catalog_selection</c>: the selection of every snapshot import.</summary>
    public const string FullCatalogSelection = CatalogAuditValues.FullCatalogSelection;

    /// <summary>The <c>catalog_imports.source_kind</c> of a seed import.</summary>
    public const string SeedSourceKind = CatalogAuditValues.SeedSourceKind;

    /// <summary>The <c>catalog_imports.source_kind</c> of a live or local snapshot import.</summary>
    public const string SnapshotSourceKind = CatalogAuditValues.SnapshotSourceKind;
}

/// <summary>
/// What to import. A seed request carries no file override; a snapshot request may name a
/// confined card file, a confined sets file, or both.
/// </summary>
/// <param name="SourceKind"><see cref="CatalogImportConstants.SeedSourceKind"/> or <see cref="CatalogImportConstants.SnapshotSourceKind"/>.</param>
/// <param name="Force">Reimport even when a no-op or skip rule applies.</param>
/// <param name="FromFile">A server-local card file, confined under <c>Catalog:ImportDirectory</c>.</param>
/// <param name="SetsFromFile">A server-local sets file, confined under <c>Catalog:ImportDirectory</c>.</param>
internal sealed record CatalogSourceRequest(
    string SourceKind,
    bool Force,
    string? FromFile = null,
    string? SetsFromFile = null)
{
    public bool IsSeed => SourceKind == CatalogImportConstants.SeedSourceKind;

    public bool IsSnapshot => SourceKind == CatalogImportConstants.SnapshotSourceKind;

    public bool HasFileOverride => FromFile is not null || SetsFromFile is not null;
}

/// <summary>
/// The provenance columns of a <c>catalog_imports</c> row: what a <c>started</c> or
/// <c>skipped</c> audit records, and what the
/// latest completed import is compared on. Timestamps are UTC whole seconds; any of them
/// may be missing.
/// </summary>
/// <param name="SourceKind">The audit's <c>source_kind</c>.</param>
/// <param name="Selection">The audit's <c>selection</c>: <c>full_default_cards</c> for a snapshot, the manifest's value for a seed.</param>
/// <param name="DownloadUri">
/// The card source URI: Scryfall's <c>download_uri</c> or, when that is absent,
/// <c>jsonl_download_uri</c>; <c>file://</c>
/// plus the confined path; or the manifest's source.
/// </param>
/// <param name="SourceUpdatedAt">The card source's update time.</param>
/// <param name="Size">The card source's size in bytes, as Scryfall (<c>size</c> or <c>compressed_size</c>) or the file system reports it.</param>
/// <param name="SetsSourceUri">The set source URI.</param>
/// <param name="SetsUpdatedAt">The set source's update time.</param>
/// <param name="SetsDigest">The lowercase hexadecimal SHA-256 of the set source bytes, or the manifest's digest for the committed set seed.</param>
internal sealed record CatalogImportProvenance(
    string SourceKind,
    string? Selection,
    string? DownloadUri,
    DateTimeOffset? SourceUpdatedAt,
    long? Size,
    string? SetsSourceUri,
    DateTimeOffset? SetsUpdatedAt,
    string? SetsDigest);

/// <summary>
/// What the no-op and skip rules read. The database half fills it twice: before the
/// <c>started</c> audit, and again under the catalog write lock.
/// </summary>
/// <param name="Request">The import request.</param>
/// <param name="Candidate">The prepared source's provenance.</param>
/// <param name="LatestCompletedImport">
/// The latest <c>completed</c> MTG <c>default_cards</c> import of any source kind, by
/// <c>finished_at</c> then <c>inserted_at</c> descending; the seed rule reads it.
/// </param>
/// <param name="LatestCompletedSnapshot">The same, restricted to <c>source_kind = 'snapshot'</c>; the snapshot rule reads it.</param>
internal sealed record CatalogImportDecisionInput(
    CatalogSourceRequest Request,
    CatalogImportProvenance Candidate,
    CatalogImportProvenance? LatestCompletedImport,
    CatalogImportProvenance? LatestCompletedSnapshot);

/// <summary>The outcome of the no-op and skip rules.</summary>
internal enum CatalogImportDecision
{
    /// <summary>Import the source.</summary>
    Import,

    /// <summary>Record a <c>skipped</c> audit with zero counts.</summary>
    SkipUnchangedSource,

    /// <summary>Return a no-op and leave no audit.</summary>
    SeedNoOp
}

/// <summary>
/// The unchanged-source and seed no-op rules: a forced request always imports, a seed is a
/// no-op when <see cref="BootstrapCurrent"/> holds, and a snapshot with no file override is
/// skipped when <see cref="ImportCurrent"/> holds against the latest completed snapshot.
/// </summary>
internal static class CatalogImportDecisionRule
{
    public static CatalogImportDecision Decide(CatalogImportDecisionInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Request.Force)
        {
            return CatalogImportDecision.Import;
        }

        if (input.Request.IsSeed)
        {
            return BootstrapCurrent(input.LatestCompletedImport, input.Candidate)
                ? CatalogImportDecision.SeedNoOp
                : CatalogImportDecision.Import;
        }

        return !input.Request.HasFileOverride &&
               input.LatestCompletedSnapshot is { } latest &&
               ImportCurrent(latest, input.Candidate)
            ? CatalogImportDecision.SkipUnchangedSource
            : CatalogImportDecision.Import;
    }

    /// <summary>
    /// Whether a seed is current: any completed <c>full_default_cards</c> snapshot is
    /// current without comparing provenance; a completed seed is current when its
    /// provenance matches; anything else is not.
    /// </summary>
    public static bool BootstrapCurrent(CatalogImportProvenance? latest, CatalogImportProvenance candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        return latest switch
        {
            { SourceKind: CatalogImportConstants.SnapshotSourceKind, Selection: CatalogImportConstants.FullCatalogSelection } => true,
            { SourceKind: CatalogImportConstants.SeedSourceKind } => ImportCurrent(latest, candidate),
            _ => false
        };
    }

    /// <summary>
    /// Whether a source is unchanged: the card URI, source update time (whole seconds), size,
    /// set URI, set digest, and selection all match. A missing source update time on
    /// either side never matches.
    /// </summary>
    public static bool ImportCurrent(CatalogImportProvenance latest, CatalogImportProvenance candidate)
    {
        ArgumentNullException.ThrowIfNull(latest);
        ArgumentNullException.ThrowIfNull(candidate);

        if (latest.SourceUpdatedAt is not { } latestUpdatedAt ||
            candidate.SourceUpdatedAt is not { } candidateUpdatedAt)
        {
            return false;
        }

        // import_selection/2 of the latest import's own kind: a seed compares with the
        // candidate bundle's selection, a snapshot with full_default_cards.
        var expectedSelection = latest.SourceKind == CatalogImportConstants.SeedSourceKind
            ? candidate.Selection
            : CatalogImportConstants.FullCatalogSelection;

        return string.Equals(latest.DownloadUri, candidate.DownloadUri, StringComparison.Ordinal) &&
               CatalogDateTimeText.TruncateToSeconds(latestUpdatedAt) == CatalogDateTimeText.TruncateToSeconds(candidateUpdatedAt) &&
               latest.Size == candidate.Size &&
               string.Equals(latest.SetsSourceUri, candidate.SetsSourceUri, StringComparison.Ordinal) &&
               string.Equals(latest.SetsDigest, candidate.SetsDigest, StringComparison.Ordinal) &&
               string.Equals(latest.Selection, expectedSelection, StringComparison.Ordinal);
    }
}
