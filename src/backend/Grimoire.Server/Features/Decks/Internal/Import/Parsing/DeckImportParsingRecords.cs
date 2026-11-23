using System.Numerics;
using Grimoire.Server.Features.Decks.Internal.Construction;

namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>An import issue's severity, Phoenix's <c>:error</c> and <c>:warning</c>.</summary>
internal enum DeckImportIssueSeverity
{
    Error,
    Warning
}

/// <summary>
/// A parser, resolver, preview, or apply issue (Phoenix <c>Decks.Import.Issue</c>): the
/// snake_case <paramref name="Code"/>, Phoenix's exact message, and the 1-based line and raw
/// line when the issue belongs to one. <paramref name="Details"/> is keyed by snake_case
/// name, ordered ordinally, and empty for every parser issue.
/// </summary>
internal sealed record DeckImportIssue(
    DeckImportIssueSeverity Severity,
    string Code,
    string Message,
    int? LineNumber,
    string? RawLine,
    IReadOnlyDictionary<string, string> Details);

/// <summary>
/// One parsed card line before resolution (Phoenix <c>Decks.Import.ParsedLine</c>). The
/// section is the storage section (a companion line is stored in the sideboard), the
/// quantity is unbounded as Elixir's <c>Integer.parse/1</c> is, <paramref name="Role"/> is
/// <c>commander</c> for a commander row and otherwise null, and <paramref name="Warnings"/>
/// holds Phoenix's snake_case row-warning codes in order.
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
/// The non-mutating result of parsing (Phoenix <c>Decks.Import.ParsedText</c>).
/// <paramref name="SourceText"/> is the newline-normalized text, or null when the bytes are
/// not valid UTF-8; <paramref name="SourceHash"/> is the lowercase SHA-256 hex of the
/// newline-normalized input (<c>\r\n</c> and <c>\r</c> become <c>\n</c>), computed on the bytes even when
/// they are not valid UTF-8, as Phoenix does. Touched sections are
/// the storage sections with at least one row.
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
