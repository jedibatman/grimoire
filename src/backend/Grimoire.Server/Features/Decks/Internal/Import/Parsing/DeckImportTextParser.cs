using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using Grimoire.Server.Features.Decks.Internal.Construction;
using static Grimoire.Server.Features.Decks.Internal.Import.Parsing.DeckImportParserTokens;
using static Grimoire.Server.Features.Decks.Internal.Import.Parsing.DeckImportText;

namespace Grimoire.Server.Features.Decks.Internal.Import.Parsing;

/// <summary>
/// The pure deck-list parser. It takes raw bytes, checks the byte limit, then UTF-8 validity,
/// then the CSV and MTGO <c>.dek</c> guards, and otherwise parses at most
/// <see cref="MaxLines"/> newline-separated lines into rows, issues, and ignored lines.
/// Quantities are unbounded and never raise an issue here.
/// </summary>
/// <remarks>
/// Whitespace and digits are spelled as explicit classes (<see cref="DeckImportText"/>):
/// ASCII in the card-line and metadata patterns, Unicode in the others, and case-insensitive
/// matching folds ASCII letters only. The patterns run on .NET's
/// <see cref="RegexOptions.NonBacktracking"/> engine, which reports the same matches and
/// captures as a backtracking engine for these constructs but in linear time, so a line of
/// up to 128,000 bytes, whatever its whitespace runs, cannot stall the parser.
/// </remarks>
internal static class DeckImportTextParser
{
    /// <summary>The byte limit, checked on the raw input.</summary>
    public const int MaxBytes = 128_000;

    /// <summary>The line limit, counted after newline normalization.</summary>
    public const int MaxLines = 1_000;

    /// <summary>The <c>.dek</c> sniff reads this many grapheme clusters.</summary>
    private const int DekSniffGraphemes = 2_000;

    private const RegexOptions PatternOptions = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// A card line: an optional <c>-</c> or <c>*</c> bullet, the quantity digits, an optional
    /// <c>x</c> or <c>X</c>, whitespace, then the rest of the line.
    /// </summary>
    private static readonly Regex CardLinePattern = new(
        $@"^{AsciiSpaceClass}*(?:[-*]{AsciiSpaceClass}*)?([0-9]+){AsciiSpaceClass}*[xX]?{AsciiSpaceClass}+(.+?){AsciiSpaceClass}*$",
        PatternOptions);

    /// <summary>
    /// A metadata line: one of six keys, optional whitespace, then a colon, matched against
    /// the ASCII-lowercased line.
    /// </summary>
    private static readonly Regex MetadataPattern = new(
        $"^(?:name|format|author|about|description|companion){AsciiSpaceClass}*:",
        PatternOptions);

    /// <summary>The <c>*F*</c> foil marker, either case.</summary>
    private static readonly Regex FoilPattern = new(@"\*[Ff]\*", PatternOptions);

    /// <summary>A <c>^...^</c> tag, such as a category with a color.</summary>
    private static readonly Regex CaretPattern = new(@"\^[^\^]*\^", PatternOptions);

    /// <summary>One leading <c>//</c>, <c>#</c>, or <c>;</c> comment prefix and the whitespace after it.</summary>
    private static readonly Regex HeaderPrefixPattern = new($"^(?://|#|;){UnicodeSpaceClass}*", PatternOptions);

    /// <summary>
    /// A parenthesized print hint at the end of the line: the name, whitespace, an
    /// alphanumeric set code in parentheses, then an optional collector number.
    /// </summary>
    private static readonly Regex ParenthesizedPrintPattern = new(
        $@"^(?<name>.+?){UnicodeSpaceClass}+\((?<set>[A-Za-z0-9]+)\){UnicodeSpaceClass}*(?<collector>[A-Za-z0-9\u2605\u2606\-]+)?{UnicodeSpaceClass}*$",
        PatternOptions);

    /// <summary>
    /// A bracketed print hint at the end of the line: the name, whitespace, a set code of two
    /// to six letters or digits in brackets, whitespace, then a required collector number.
    /// </summary>
    private static readonly Regex BracketedPrintPattern = new(
        $@"^(?<name>.+?){UnicodeSpaceClass}+\[(?<set>[A-Za-z0-9]{{2,6}})\]{UnicodeSpaceClass}+(?<collector>[A-Za-z0-9\u2605\u2606\-]+){UnicodeSpaceClass}*$",
        PatternOptions);

    /// <summary>A trailing bracketed category, such as <c>[Ramp]</c>, after whitespace.</summary>
    private static readonly Regex TrailingCategoryPattern = new(
        $@"{UnicodeSpaceClass}+\[[^\]]+\]{UnicodeSpaceClass}*$",
        PatternOptions);

    private static readonly string[] CommentPrefixes = ["#", "//", ";"];

    private static readonly string[] IgnoredSectionHeaders = ["tokens", "token", "attractions", "stickers", "planes", "schemes"];

    private static readonly IReadOnlyDictionary<string, string> NoDetails = ReadOnlyDictionary<string, string>.Empty;

    /// <summary>Parses raw import bytes with the default limits.</summary>
    public static DeckImportParseResult Parse(ReadOnlySpan<byte> input) => Parse(input, MaxBytes, MaxLines);

    /// <summary>Parses raw import bytes with explicit byte and line limits.</summary>
    public static DeckImportParseResult Parse(ReadOnlySpan<byte> input, int maxBytes, int maxLines)
    {
        var normalized = NormalizeNewlines(input);
        var sourceHash = Convert.ToHexStringLower(SHA256.HashData(normalized));
        var sourceText = Utf8.IsValid(input) ? StrictUtf8.GetString(normalized) : null;

        if (input.Length > maxBytes)
        {
            return Failure(sourceText, sourceHash, InputTooLarge, InputTooLargeMessage);
        }

        if (sourceText is null)
        {
            return Failure(null, sourceHash, InvalidEncoding, InvalidEncodingMessage);
        }

        if (IsCsvLike(sourceText))
        {
            return Failure(sourceText, sourceHash, UnsupportedFormat, CsvMessage);
        }

        if (IsStructuredDekLike(sourceText))
        {
            return Failure(sourceText, sourceHash, UnsupportedFormat, DekMessage);
        }

        return ParseLines(sourceText, sourceHash, maxLines);
    }

    /// <summary>
    /// Newline normalization on bytes: <c>\r\n</c> then any remaining <c>\r</c> become
    /// <c>\n</c>. The source hash covers this result even when the bytes are not UTF-8, and
    /// neither byte can sit inside a multi-byte sequence, so validity is unchanged.
    /// </summary>
    private static byte[] NormalizeNewlines(ReadOnlySpan<byte> input)
    {
        var output = new byte[input.Length];
        var length = 0;
        for (var index = 0; index < input.Length; index++)
        {
            var value = input[index];
            if (value == (byte)'\r')
            {
                output[length++] = (byte)'\n';
                if (index + 1 < input.Length && input[index + 1] == (byte)'\n')
                {
                    index++;
                }

                continue;
            }

            output[length++] = value;
        }

        return output.AsSpan(0, length).ToArray();
    }

    private static DeckImportParseResult Failure(string? sourceText, string sourceHash, string code, string message) =>
        new(sourceText, sourceHash, [], [Error(code, message, null, null)], [], new HashSet<DeckSection>(), IsValid: false);

    private static DeckImportParseResult ParseLines(string sourceText, string sourceHash, int maxLines)
    {
        var lines = sourceText.Split('\n');
        var issues = new List<DeckImportIssue>();
        if (lines.Length > maxLines)
        {
            lines = lines[..maxLines];
            issues.Add(Error(TooManyLines, TooManyLinesMessage(maxLines), null, null));
        }

        var rows = new List<DeckImportParsedRow>();
        var ignored = new List<DeckImportIgnoredLine>();
        var section = ParseSection.Mainboard;

        for (var index = 0; index < lines.Length; index++)
        {
            var rawLine = lines[index];
            var lineNumber = index + 1;
            var trimmed = Trim(StripBom(rawLine));

            if (trimmed.Length == 0)
            {
                section = section is ParseSection.Commander or ParseSection.Companion or ParseSection.Ignored
                    ? ParseSection.Mainboard
                    : section;
                continue;
            }

            if (SectionHeader(trimmed) is { } header)
            {
                ignored.Add(new DeckImportIgnoredLine(lineNumber, rawLine, SectionHeaderReason));
                section = header;
            }
            else if (IsIgnoredSectionHeader(trimmed))
            {
                ignored.Add(new DeckImportIgnoredLine(lineNumber, rawLine, IgnoredSectionReason));
                section = ParseSection.Ignored;
            }
            else if (CommentPrefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.Ordinal)))
            {
                ignored.Add(new DeckImportIgnoredLine(lineNumber, rawLine, CommentReason));
            }
            else if (MetadataPattern.IsMatch(AsciiDowncase(trimmed)))
            {
                ignored.Add(new DeckImportIgnoredLine(lineNumber, rawLine, MetadataReason));
            }
            else if (section == ParseSection.Ignored)
            {
                ignored.Add(new DeckImportIgnoredLine(lineNumber, rawLine, IgnoredSectionReason));
            }
            else if (ParseCardLine(trimmed, rawLine, lineNumber, section) is { } row)
            {
                rows.Add(row);
            }
            else
            {
                issues.Add(Error(InvalidLine, InvalidLineMessage, lineNumber, rawLine));
            }
        }

        return new DeckImportParseResult(
            sourceText,
            sourceHash,
            rows,
            issues,
            ignored,
            rows.Select(static row => row.Section).ToHashSet(),
            IsValid: rows.Count > 0 && issues.TrueForAll(static issue => issue.Severity != DeckImportIssueSeverity.Error));
    }

    private static DeckImportParsedRow? ParseCardLine(string trimmed, string rawLine, int lineNumber, ParseSection section)
    {
        var match = CardLinePattern.Match(StripAdornments(trimmed));
        if (!match.Success)
        {
            return null;
        }

        // The quantity is the digits' unbounded value; only zero is rejected.
        var quantity = BigInteger.Parse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture);
        if (quantity <= BigInteger.Zero)
        {
            return null;
        }

        var rest = StripAdornments(match.Groups[2].Value);
        var (hintName, setCode, collectorNumber) = ExtractSetAndCollector(rest);
        var name = Trim(TrailingCategoryPattern.Replace(hintName, string.Empty));
        if (name.Length == 0)
        {
            return null;
        }

        var warnings = new List<string>(2);
        if (setCode is not null && collectorNumber is null)
        {
            warnings.Add(SetWithoutCollectorWarning);
        }

        if (section == ParseSection.Companion)
        {
            warnings.Add(CompanionAsSideboardWarning);
        }

        var storageSection = section switch
        {
            ParseSection.Mainboard => DeckSection.Mainboard,
            ParseSection.Sideboard or ParseSection.Companion => DeckSection.Sideboard,
            ParseSection.Maybeboard => DeckSection.Maybeboard,
            ParseSection.Commander => DeckSection.Commander,
            _ => throw new InvalidOperationException($"No card row is parsed in the {section} section.")
        };

        return new DeckImportParsedRow(
            lineNumber,
            rawLine,
            storageSection,
            quantity,
            name,
            setCode,
            collectorNumber,
            storageSection == DeckSection.Commander ? CommanderRole : null,
            [.. warnings]);
    }

    /// <summary>Removes <c>*F*</c> foil markers, then <c>^...^</c> tags, then trims.</summary>
    private static string StripAdornments(string line) =>
        Trim(CaretPattern.Replace(FoilPattern.Replace(line, string.Empty), string.Empty));

    /// <summary>Splits off a print hint: the parenthesized shape first, then the bracketed one.</summary>
    private static (string Name, string? SetCode, string? CollectorNumber) ExtractSetAndCollector(string rest)
    {
        var match = ParenthesizedPrintPattern.Match(rest);
        if (!match.Success)
        {
            match = BracketedPrintPattern.Match(rest);
        }

        if (!match.Success)
        {
            return (rest, null, null);
        }

        var collector = match.Groups["collector"];
        return (
            match.Groups["name"].Value,
            match.Groups["set"].Value.ToUpperInvariant(),
            NormalizeCollector(collector.Success ? collector.Value : string.Empty));
    }

    /// <summary>
    /// Trims a collector number and drops its leading <c>#</c> marks; an absent or empty one
    /// is null.
    /// </summary>
    private static string? NormalizeCollector(string value)
    {
        var normalized = Trim(value).TrimStart('#');
        return normalized.Length == 0 ? null : normalized;
    }

    private static ParseSection? SectionHeader(string line) => HeaderKey(line) switch
    {
        "deck" or "main" or "main deck" or "maindeck" or "mainboard" => ParseSection.Mainboard,
        "sideboard" or "side board" or "sb" => ParseSection.Sideboard,
        "maybeboard" or "maybe" or "considering" => ParseSection.Maybeboard,
        "commander" or "commanders" => ParseSection.Commander,
        "companion" => ParseSection.Companion,
        _ => null
    };

    private static bool IsIgnoredSectionHeader(string line) =>
        IgnoredSectionHeaders.Contains(HeaderKey(line), StringComparer.Ordinal);

    /// <summary>A section header's key: trim, drop one comment prefix, drop trailing colons, downcase.</summary>
    private static string HeaderKey(string line) =>
        Downcase(HeaderPrefixPattern.Replace(Trim(line), string.Empty, 1).TrimEnd(':'));

    /// <summary>Removes one leading U+FEFF byte order mark from a line.</summary>
    private static string StripBom(string line) => line.StartsWith('\uFEFF') ? line[1..] : line;

    /// <summary>
    /// CSV input: the first line that is not blank after trimming contains a comma and,
    /// lowercased, <c>quantity</c>, <c>card</c>, or <c>name</c>.
    /// </summary>
    private static bool IsCsvLike(string text)
    {
        var line = text.Split('\n').FirstOrDefault(static line => Trim(line).Length > 0);
        if (line is null || !line.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        var lowered = Downcase(line);
        return lowered.Contains("quantity", StringComparison.Ordinal) ||
               lowered.Contains("card", StringComparison.Ordinal) ||
               lowered.Contains("name", StringComparison.Ordinal);
    }

    /// <summary>MTGO <c>.dek</c> input: an XML deck marker in the first 2,000 grapheme clusters.</summary>
    private static bool IsStructuredDekLike(string text)
    {
        var lowered = Downcase(SliceGraphemes(text, DekSniffGraphemes));
        return lowered.Contains("<deck", StringComparison.Ordinal) ||
               lowered.Contains("<cards", StringComparison.Ordinal) ||
               lowered.Contains("<?xml", StringComparison.Ordinal);
    }

    private static DeckImportIssue Error(string code, string message, int? lineNumber, string? rawLine) =>
        new(DeckImportIssueSeverity.Error, code, message, lineNumber, rawLine, NoDetails);

    /// <summary>
    /// The parser's section state: the storage sections plus Companion (stored in the
    /// sideboard) and Ignored. A blank line ends Commander, Companion, and Ignored.
    /// </summary>
    private enum ParseSection
    {
        Mainboard,
        Sideboard,
        Maybeboard,
        Commander,
        Companion,
        Ignored
    }
}
