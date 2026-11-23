namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// Phoenix's parser issue codes, row-warning codes, ignored-line reasons, and messages
/// (<c>Grimoire.Decks.Import</c>), as snake_case strings.
/// </summary>
internal static class DeckImportParserTokens
{
    public const string InputTooLarge = "input_too_large";
    public const string InvalidEncoding = "invalid_encoding";
    public const string UnsupportedFormat = "unsupported_format";
    public const string TooManyLines = "too_many_lines";
    public const string InvalidLine = "invalid_line";

    public const string InputTooLargeMessage = "Deck import text is too large.";
    public const string InvalidEncodingMessage = "Deck import text must be UTF-8.";
    public const string CsvMessage = "CSV deck imports are not supported in this import flow.";
    public const string DekMessage = "MTGO .dek deck imports are not supported in this import flow.";
    public const string InvalidLineMessage = "Line must look like '<quantity> <card name>'.";

    /// <summary>A print hint with a set code and no collector number.</summary>
    public const string SetWithoutCollectorWarning = "set_without_collector";

    /// <summary>A Companion-section row, stored in the sideboard.</summary>
    public const string CompanionAsSideboardWarning = "companion_as_sideboard";

    public const string SectionHeaderReason = "section_header";
    public const string IgnoredSectionReason = "ignored_section";
    public const string CommentReason = "comment";
    public const string MetadataReason = "metadata";

    /// <summary>The role a Commander-section row carries.</summary>
    public const string CommanderRole = "commander";

    /// <summary>Phoenix's <c>"Deck import is limited to #{max_lines} lines."</c></summary>
    public static string TooManyLinesMessage(int maxLines) =>
        $"Deck import is limited to {maxLines.ToString(System.Globalization.CultureInfo.InvariantCulture)} lines.";
}
