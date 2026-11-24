using System.Numerics;
using Grimoire.Server.Features.Decks.Internal.Construction;

namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>An import issue's severity; any error makes a parse invalid.</summary>
internal enum DeckImportIssueSeverity
{
    Error,
    Warning
}

/// <summary>
/// A parser, resolver, preview, or apply issue: the snake_case <paramref name="Code"/>, its
/// user-facing message, and the 1-based line and raw line when the issue belongs to one.
/// <paramref name="Details"/> is keyed by snake_case name, ordered ordinally, and empty for
/// every parser issue.
/// </summary>
internal sealed record DeckImportIssue(
    DeckImportIssueSeverity Severity,
    string Code,
    string Message,
    int? LineNumber,
    string? RawLine,
    IReadOnlyDictionary<string, string> Details);

/// <summary>
/// One parsed card line before resolution. The section is the storage section (a companion
/// line is stored in the sideboard), the quantity is the unbounded decimal value of the
/// line's digits, <paramref name="Role"/> is <c>commander</c> for a commander row and
/// otherwise null, and <paramref name="Warnings"/> holds the snake_case row-warning codes in
/// order.
/// </summary>
internal sealed record DeckImportParsedRow(
    int LineNumber,
    string RawLine,
    DeckSection Section,
    BigInteger Quantity,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    string? Role,
    IReadOnlyList<string> Warnings);

/// <summary>
/// The non-mutating result of parsing. <paramref name="SourceText"/> is the
/// newline-normalized text, or null when the bytes are not valid UTF-8;
/// <paramref name="SourceHash"/> is the lowercase SHA-256 hex of the newline-normalized input
/// (<c>\r\n</c> and <c>\r</c> become <c>\n</c>), computed on the bytes even when they are not
/// valid UTF-8. Touched sections are the storage sections with at least one row.
/// </summary>
internal sealed record DeckImportParseResult(
    string? SourceText,
    string SourceHash,
    IReadOnlyList<DeckImportParsedRow> Rows,
    IReadOnlyList<DeckImportIssue> Issues,
    IReadOnlyList<DeckImportIgnoredLine> IgnoredLines,
    IReadOnlySet<DeckSection> TouchedSections,
    bool IsValid);

/// <summary>A metadata or ignored-section line the parser skipped, with its reason code.</summary>
internal sealed record DeckImportIgnoredLine(int LineNumber, string RawLine, string Reason);
