using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Oracle text presentation, ported from Phoenix
/// <c>CardPresentation.oracle_text_paragraphs/2</c>, <c>oracle_text_lines/2</c>, and
/// <c>oracle_text_segments/2</c>.
/// </summary>
internal sealed class OracleTextProductRule : IProductRule
{
    /// <summary>
    /// The scalar Oracle text: the lines that are not empty strings, joined by line feeds.
    /// A line of only spaces is not empty and is kept, as in Phoenix.
    /// </summary>
    public static string Scalar(string? oracleText)
    {
        return string.Join('\n', (oracleText ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Display lines split on line feeds. Leading and trailing blank lines are trimmed and
    /// interior blank lines kept; a blank line has no segments.
    /// </summary>
    public static IReadOnlyList<CatalogOracleTextLine> Lines(string? oracleText)
    {
        var lines = (oracleText ?? string.Empty).Split('\n');
        var start = 0;
        var end = lines.Length;
        while (start < end && CatalogText.IsBlank(lines[start]))
        {
            start++;
        }

        while (end > start && CatalogText.IsBlank(lines[end - 1]))
        {
            end--;
        }

        return [.. lines[start..end].Select(static line => CatalogText.IsBlank(line)
            ? new CatalogOracleTextLine(true, line, [])
            : new CatalogOracleTextLine(false, line, SymbolProductRule.InlineSegments(line)))];
    }

    /// <summary>Each display line's segments.</summary>
    public static IReadOnlyList<IReadOnlyList<CatalogOracleTextSegment>> Segments(IReadOnlyList<CatalogOracleTextLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return [.. lines.Select(static line => line.Segments)];
    }
}
