using System.Numerics;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;

namespace Grimoire.Server.Features.Decks.Internal.Import.Preview;

/// <summary>An import save mode. There is no default, alias, or fallback.</summary>
internal enum DeckImportMode
{
    /// <summary>Add quantities to matching entry keys, insert new keys, and append commanders not already designated.</summary>
    MergeAdd,

    /// <summary>
    /// Delete and recreate only the entry sections that have resolved rows, and replace the
    /// commander list only when resolved commander rows exist.
    /// </summary>
    ReplaceTouchedSections,

    /// <summary>Delete every entry and commander and insert the grouped import.</summary>
    ReplaceAll
}

/// <summary>The wire tokens of <see cref="DeckImportMode"/>.</summary>
internal static class DeckImportModeTokens
{
    public const string MergeAdd = "merge_add";
    public const string ReplaceTouchedSections = "replace_touched_sections";
    public const string ReplaceAll = "replace_all";

    public static string ToToken(DeckImportMode mode) => mode switch
    {
        DeckImportMode.MergeAdd => MergeAdd,
        DeckImportMode.ReplaceTouchedSections => ReplaceTouchedSections,
        DeckImportMode.ReplaceAll => ReplaceAll,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };

    /// <summary>
    /// Parses exactly one of the three tokens (ordinal, case-sensitive). Null, empty,
    /// <c>merge</c>, <c>replace-all</c>, and every other value fail; the transport answers
    /// them as a validation failure on <c>mode</c>.
    /// </summary>
    public static bool TryParse(string? token, out DeckImportMode mode)
    {
        DeckImportMode? parsed = token switch
        {
            MergeAdd => DeckImportMode.MergeAdd,
            ReplaceTouchedSections => DeckImportMode.ReplaceTouchedSections,
            ReplaceAll => DeckImportMode.ReplaceAll,
            _ => null
        };
        mode = parsed.GetValueOrDefault();
        return parsed.HasValue;
    }
}

/// <summary>Where a preview's bytes came from; the previewed event's <c>source</c> token.</summary>
internal enum DeckImportSource
{
    /// <summary>Pasted text, whose UTF-8 bytes go to the parser (token <c>text</c>).</summary>
    Text,

    /// <summary>One uploaded file, whose raw bytes go to the parser (token <c>file</c>).</summary>
    File
}

/// <summary>One parsed row with its resolution.</summary>
/// <param name="LineNumber">The 1-based line.</param>
/// <param name="RawLine">The line as written.</param>
/// <param name="Section">
/// The storage section; <see cref="DeckSection.Commander"/> for a commander row.
/// </param>
/// <param name="Quantity">
/// The unbounded parsed quantity. The transport writes it through a converter as a JSON integer with
/// its exact decimal digits, documented in OpenAPI as <c>type: integer</c> with no
/// <c>format</c>. It is display-only: a value beyond 2,147,483,647 already carries a
/// <c>quantity_too_large</c> issue, and apply never reads it back because it parses the
/// source text again.
/// </param>
/// <param name="Name">The card name as written.</param>
/// <param name="SetCode">The print hint's set code, if any.</param>
/// <param name="CollectorNumber">The print hint's collector number, if any.</param>
/// <param name="Role">The role, <c>commander</c> for a commander row, otherwise null.</param>
/// <param name="Status">How the row resolved; its wire token is the snake_case name.</param>
/// <param name="OracleCard">The resolved Oracle card, or null unless resolved.</param>
/// <param name="CatalogPrintId">The print chosen by the row's print hint, or null.</param>
/// <param name="Candidates">An ambiguous row's candidates, by name and then identifier; otherwise empty.</param>
/// <param name="Warnings">The parser's row-warning tokens, then the resolver's, in order.</param>
internal sealed record DeckImportPreviewRow(
    int LineNumber,
    string RawLine,
    DeckSection Section,
    BigInteger Quantity,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string? Role,
    DeckCatalogResolutionStatus Status,
    DeckCatalogOracleCard? OracleCard,
    Guid? CatalogPrintId,
    IReadOnlyList<DeckCatalogOracleCard> Candidates,
    IReadOnlyList<string> Warnings);

/// <summary>
/// What an apply of the preview's mode would change, counted against the deck as the preview
/// read it, after grouping duplicate entry rows and keeping one commander row per Oracle card.
/// The applied event reports <c>inserted</c> as <see cref="EntriesToInsert"/> plus
/// <see cref="CommandersToInsert"/>, <c>updated</c> as <see cref="EntriesToUpdate"/>, and
/// <c>deleted</c> as <see cref="EntriesToDelete"/> plus <see cref="CommandersToDelete"/>.
/// </summary>
/// <param name="TouchedSections">
/// The entry sections with resolved rows, plus <see cref="DeckSection.Commander"/> when resolved
/// commander rows exist, ordered by token ordinally (<c>commander</c>, <c>mainboard</c>,
/// <c>maybeboard</c>, <c>sideboard</c>).
/// </param>
internal sealed record DeckImportMutationSummary(
    int EntriesToInsert,
    int EntriesToUpdate,
    int EntriesToDelete,
    int CommandersToInsert,
    int CommandersToDelete,
    IReadOnlyList<DeckSection> TouchedSections);

/// <summary>
/// A non-mutating import preview. The server keeps none of it; the browser holds it and an
/// apply resends <see cref="SourceText"/>, the mode, and both fingerprints.
/// <para>
/// <b>Issues</b> are <see cref="DeckImportIssue"/> records in assembly order: the empty-import
/// issue, then the integrity issues (<c>commander_entry_duplicate</c> before
/// <c>commander_import_not_supported</c>), then parser issues, row-warning issues, resolution
/// issues, and <c>quantity_too_large</c>. Details are empty except for
/// <c>commander_entry_duplicate</c>, whose <c>oracle_card_ids</c> holds the duplicated Oracle
/// card identifiers as lowercase hyphenated text, sorted ordinally (PostgreSQL <c>uuid</c>
/// order) and joined by commas, and <c>commander_import_not_supported</c>, whose
/// <c>format</c> holds the deck's format token.
/// </para>
/// <para>
/// <b>On the wire</b> detail keys are data tokens, written as-is in snake_case and never
/// camelCased, and each value is the string above: the comma-joined, sorted
/// <c>oracle_card_ids</c> string is the wire form, not a JSON array.
/// </para>
/// </summary>
/// <param name="Mode">The previewed mode.</param>
/// <param name="SourceText">The decoded, newline-normalized source, or null when the bytes are not valid UTF-8.</param>
/// <param name="SourceHash">The parser's lowercase SHA-256 hex of the newline-normalized bytes.</param>
/// <param name="DeckFingerprint">The deck content fingerprint, read in the preview's snapshot.</param>
/// <param name="PreviewFingerprint">
/// The opaque SHA-256 over the canonical text of the mode, source hash, deck fingerprint,
/// completeness, every row's line number, section, quantity, name, status, resolved Oracle
/// card, and resolved print, and every issue's severity, code, line number, and message.
/// </param>
/// <param name="Rows">
/// Every parsed row with its resolution, in line order; empty when the parse has an error or
/// the catalog could not resolve (<c>catalog_not_synced</c>).
/// </param>
/// <param name="Issues">The issues; see the summary.</param>
/// <param name="MutationSummary">What an apply would change.</param>
/// <param name="Complete">At least one resolved row and no error-severity issue; warnings never block it.</param>
internal sealed record DeckImportPreview(
    DeckImportMode Mode,
    string? SourceText,
    string SourceHash,
    string DeckFingerprint,
    string PreviewFingerprint,
    IReadOnlyList<DeckImportPreviewRow> Rows,
    IReadOnlyList<DeckImportIssue> Issues,
    DeckImportMutationSummary MutationSummary,
    bool Complete);
