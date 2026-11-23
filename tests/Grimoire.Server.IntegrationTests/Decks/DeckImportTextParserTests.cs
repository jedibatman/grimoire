using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;

namespace Grimoire.Server.IntegrationTests.Decks;

/// <summary>
/// The deck-list parser (migrate-decks-and-import design Decision 6, task 2.2): every scenario of
/// the baseline requirement "Bounded Text Decklist Grammar And Explicit Unsupported Formats",
/// every grammar case of Phoenix's <c>deck_import_test.exs</c> and <c>decks_test.exs</c>, and
/// each pinned detail. Expected values were checked against Phoenix's <c>parse_text/1</c>; the
/// corpus parity run (<see cref="DeckImportParityRunnerTests"/>) compares every field.
/// </summary>
public sealed class DeckImportTextParserTests
{
    private static DeckImportParseResult Parse(string text) => DeckImportTextParser.Parse(Encoding.UTF8.GetBytes(text));

    private static DeckImportParseResult ParseCorpus(string file) => DeckImportTextParser.Parse(DeckImportCorpus.Read(file));

    private static string Describe(DeckImportParsedRow row) =>
        $"{row.LineNumber}|{row.Section}|{row.Quantity}|{row.Name}|{row.SetCode ?? "nil"}|{row.CollectorNumber ?? "nil"}|{row.Role ?? "nil"}|{string.Join(",", row.Warnings)}";

    private static string[] Describe(DeckImportParseResult result) => [.. result.Rows.Select(Describe)];

    private static string[] Codes(DeckImportParseResult result) =>
        [.. result.Issues.Select(static issue => issue.LineNumber is { } line ? $"{issue.Code}@{line}" : issue.Code)];

    // Phoenix deck_import_test.exs

    [Fact]
    public void PhoenixParsesBroadLineOrientedListsWithHeadersAndPrintHints()
    {
        var result = ParseCorpus("phoenix/import-broad-list.txt");

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(
            [
                "2|Commander|1|Niv-Mizzet, Parun|GRN|192|commander|",
                "5|Mainboard|4|Lightning Bolt|nil|nil|nil|",
                "6|Mainboard|2|Counterspell|2X2|50|nil|",
                "7|Mainboard|1|Sol Ring|nil|nil|nil|",
                "8|Mainboard|3|Fire // Ice|nil|nil|nil|",
                "11|Sideboard|1|Pyroblast|nil|nil|nil|",
                "14|Sideboard|1|Jegantha, the Wellspring|nil|nil|nil|companion_as_sideboard",
                "17|Maybeboard|1|Rhystic Study|nil|nil|nil|"
            ],
            Describe(result));
        Assert.Equal(
            new HashSet<DeckSection> { DeckSection.Commander, DeckSection.Mainboard, DeckSection.Sideboard, DeckSection.Maybeboard },
            result.TouchedSections);
    }

    [Fact]
    public void PhoenixParsesManaBoxSlashSectionExportsWithCommanderAndFoilAdornments()
    {
        var result = ParseCorpus("phoenix/import-manabox-slash-sections.txt");

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(
            ["2|Commander|1|Kilo, Apogee Mind|EOC|3|commander|", "4|Mainboard|1|Sol Ring|EOC|57|nil|"],
            Describe(result));
    }

    [Fact]
    public void PhoenixKeepsCommentsMetadataAndIgnoredSectionsOutOfParsedRows()
    {
        var result = ParseCorpus("phoenix/import-comments-metadata-ignored.txt");

        Assert.True(result.IsValid);
        Assert.Equal(["6|Mainboard|1|Island|nil|nil|nil|"], Describe(result));
        Assert.Equal(
            ["metadata", "comment", "ignored_section", "ignored_section", "section_header"],
            result.IgnoredLines.Select(static line => line.Reason));
        Assert.Equal([1, 2, 3, 4, 5], result.IgnoredLines.Select(static line => line.LineNumber));
    }

    [Fact]
    public void PhoenixSurfacesInvalidLinesWithoutMutatingThemIntoCardNames()
    {
        var result = Parse("Lightning Bolt");

        Assert.False(result.IsValid);
        Assert.Empty(result.Rows);
        var issue = Assert.Single(result.Issues);
        Assert.Equal(DeckImportIssueSeverity.Error, issue.Severity);
        Assert.Equal("invalid_line", issue.Code);
        Assert.Equal("Line must look like '<quantity> <card name>'.", issue.Message);
        Assert.Equal(1, issue.LineNumber);
        Assert.Equal("Lightning Bolt", issue.RawLine);
        Assert.Empty(issue.Details);
    }

    [Fact]
    public void PhoenixRejectsCsvAndStructuredMtgoDekInputsExplicitly()
    {
        var csv = Parse("Quantity,Name\n4,Lightning Bolt\n");
        var dek = Parse("""<Deck><Cards CatID="1" Quantity="4" /></Deck>""");

        Assert.False(csv.IsValid);
        var csvIssue = Assert.Single(csv.Issues);
        Assert.Equal("unsupported_format", csvIssue.Code);
        Assert.Equal("CSV deck imports are not supported in this import flow.", csvIssue.Message);
        Assert.Null(csvIssue.LineNumber);

        Assert.False(dek.IsValid);
        var dekIssue = Assert.Single(dek.Issues);
        Assert.Equal("unsupported_format", dekIssue.Code);
        Assert.Equal("MTGO .dek deck imports are not supported in this import flow.", dekIssue.Message);
    }

    [Fact]
    public void PhoenixRejectsInvalidUtf8AndOverLimitInput()
    {
        var encoding = DeckImportTextParser.Parse([255, 254, 253]);
        var size = DeckImportTextParser.Parse(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("1 Island\n", 20))), 12, 1_000);

        Assert.False(encoding.IsValid);
        Assert.Equal(["invalid_encoding"], Codes(encoding));
        Assert.Equal("Deck import text must be UTF-8.", encoding.Issues[0].Message);
        Assert.False(size.IsValid);
        Assert.Equal(["input_too_large"], Codes(size));
        Assert.Equal("Deck import text is too large.", size.Issues[0].Message);
    }

    // Phoenix decks_test.exs import texts

    public static TheoryData<string, string[]> PhoenixDecksTestTexts => new()
    {
        { "phoenix/decks-create-with-import.txt", ["1|Mainboard|4|Lightning Bolt|nil|nil|nil|", "2|Mainboard|2|Island|nil|nil|nil|"] },
        { "phoenix/decks-missing-catalog-card.txt", ["1|Mainboard|1|Missing Catalog Card|nil|nil|nil|"] },
        { "phoenix/decks-merge-add.txt", ["1|Mainboard|2|Lightning Bolt|nil|nil|nil|", "2|Mainboard|3|Sol Ring|nil|nil|nil|"] },
        {
            "phoenix/decks-manabox-commander-prints.txt",
            ["2|Commander|1|Kilo, Apogee Mind|EOC|3|commander|", "4|Mainboard|2|Island|EOE|270|nil|", "5|Mainboard|1|Island|EOE|269|nil|"]
        },
        { "phoenix/decks-sideboard-only.txt", ["2|Sideboard|3|Negate|nil|nil|nil|"] },
        { "phoenix/decks-single-island.txt", ["1|Mainboard|1|Island|nil|nil|nil|"] },
        { "phoenix/decks-companion.txt", ["2|Sideboard|1|Jegantha, the Wellspring|nil|nil|nil|companion_as_sideboard"] },
        { "phoenix/decks-commander.txt", ["2|Commander|1|Niv-Mizzet, Parun|nil|nil|commander|"] },
        { "phoenix/decks-commander-and-entry.txt", ["2|Commander|1|Niv-Mizzet, Parun|nil|nil|commander|", "4|Mainboard|1|Niv-Mizzet, Parun|nil|nil|nil|"] }
    };

    [Theory]
    [MemberData(nameof(PhoenixDecksTestTexts))]
    public void PhoenixDecksTestImportTextsParseAsPhoenixDoes(string file, string[] rows)
    {
        var result = ParseCorpus(file);

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(rows, Describe(result));
    }

    [Fact]
    public void SideboardOnlyImportTouchesOnlyTheSideboard()
    {
        Assert.Equal(new HashSet<DeckSection> { DeckSection.Sideboard }, ParseCorpus("phoenix/decks-sideboard-only.txt").TouchedSections);
    }

    // Baseline scenario: Common text deck list is parsed

    [Fact]
    public void CommonTextDeckListIsParsed()
    {
        var result = Parse(
            "\uFEFF- 1 Sol Ring *F* [Ramp]\n* 4x Lightning Bolt (M10) 146\n2 X Counterspell [2X2] 50 *F*\n1 Rhystic Study ^Draw,#457b9d^\n1 Arcane Signet (C21) \u2605263 ^Ramp^\n");

        Assert.True(result.IsValid);
        Assert.Equal(
            [
                "1|Mainboard|1|Sol Ring|nil|nil|nil|",
                "2|Mainboard|4|Lightning Bolt|M10|146|nil|",
                "3|Mainboard|2|Counterspell|2X2|50|nil|",
                "4|Mainboard|1|Rhystic Study|nil|nil|nil|",
                "5|Mainboard|1|Arcane Signet|C21|\u2605263|nil|"
            ],
            Describe(result));
        Assert.Equal("\uFEFF- 1 Sol Ring *F* [Ramp]", result.Rows[0].RawLine);
    }

    public static TheoryData<string, string> PrintHintShapes => new()
    {
        { "1 Sol Ring (c21) 263a", "Sol Ring|C21|263a" },
        { "1 Sol Ring (C21)263", "Sol Ring|C21|263" },
        { "1 Sol Ring (LONGSETCODE1) 7", "Sol Ring|LONGSETCODE1|7" },
        { "1 Sol Ring [ABCDEF] 1", "Sol Ring|ABCDEF|1" },
        { "1 Sol Ring [A] 1", "Sol Ring [A] 1|nil|nil" },
        { "1 Sol Ring [ABCDEFG] 1", "Sol Ring [ABCDEFG] 1|nil|nil" },
        { "1 Sol Ring [M10]", "Sol Ring|nil|nil" },
        { "1 Sol Ring (M10) #146", "Sol Ring (M10) #146|nil|nil" },
        { "1 Sol Ring (M10) 12-b\u2606", "Sol Ring|M10|12-b\u2606" },
        { "1 Sol Ring(M10) 1", "Sol Ring(M10) 1|nil|nil" },
        { "1 Fire // Ice (MH2) 290", "Fire // Ice|MH2|290" },
        { "1 Sol Ring (M10) (M11) 2", "Sol Ring (M10)|M11|2" }
    };

    [Theory]
    [MemberData(nameof(PrintHintShapes))]
    public void PrintHintsAreRecordedOnlyInTheirRecognizedShapes(string line, string expected)
    {
        var row = Assert.Single(Parse(line).Rows);

        Assert.Equal(expected, $"{row.Name}|{row.SetCode ?? "nil"}|{row.CollectorNumber ?? "nil"}");
    }

    // Baseline scenario: Print hint is followed by another trailing adornment

    [Fact]
    public void PrintHintFollowedByATrailingCategoryIsNotPreserved()
    {
        var row = Assert.Single(Parse("1 Sol Ring (C21) 263 [Ramp]\n").Rows);

        Assert.Equal("Sol Ring (C21) 263", row.Name);
        Assert.Null(row.SetCode);
        Assert.Null(row.CollectorNumber);
    }

    // Baseline scenario: Section headers route parsed rows

    public static TheoryData<string, string, string> SectionHeaders => new()
    {
        { "Deck", "Mainboard", "" },
        { "MAIN", "Mainboard", "" },
        { "Main Deck", "Mainboard", "" },
        { "maindeck:", "Mainboard", "" },
        { "Mainboard::", "Mainboard", "" },
        { "# Sideboard", "Sideboard", "" },
        { "// Side Board", "Sideboard", "" },
        { "; SB", "Sideboard", "" },
        { "Maybeboard", "Maybeboard", "" },
        { "maybe:", "Maybeboard", "" },
        { "Considering", "Maybeboard", "" },
        { "COMMANDER", "Commander", "commander" },
        { "//Commanders:", "Commander", "commander" },
        { "Companion", "Sideboard", "" },
        { "#\u00A0Maybe", "Maybeboard", "" },
        { "#\u180EMaybe", "Maybeboard", "" }
    };

    [Theory]
    [MemberData(nameof(SectionHeaders))]
    public void SectionHeadersRouteParsedRows(string header, string section, string role)
    {
        var result = Parse($"Sideboard\n{header}\n1 Island\n");

        var row = Assert.Single(result.Rows);
        Assert.Equal(Enum.Parse<DeckSection>(section), row.Section);
        Assert.Equal(role.Length == 0 ? null : role, row.Role);
        Assert.Equal(
            header == "Companion" ? ["companion_as_sideboard"] : [],
            row.Warnings);
        Assert.Equal(["section_header", "section_header"], result.IgnoredLines.Select(static line => line.Reason));
    }

    [Theory]
    [InlineData("Sideboard :")]
    [InlineData("MA\u0130N")]
    [InlineData("Sideboard:Extra")]
    public void NearMissHeadersAreInvalidCardLines(string header)
    {
        Assert.Equal(["invalid_line@1"], Codes(Parse($"{header}\n1 Island\n")));
    }

    [Fact]
    public void DoubleCommentPrefixIsACommentNotAHeader()
    {
        var result = Parse("Sideboard\n// // Commander\n1 Island\n");

        Assert.Equal(DeckSection.Sideboard, Assert.Single(result.Rows).Section);
        Assert.Equal(["section_header", "comment"], result.IgnoredLines.Select(static line => line.Reason));
    }

    // Baseline scenario: Non-card export lines are ignored

    [Fact]
    public void NonCardExportLinesAreIgnored()
    {
        var result = Parse(
            "Name: Burn\n\n# comment\n// comment\n; comment\nFORMAT : modern\nauthor:\nAbout: x\nDescription:x\nCompanion: Lurrus\nTokens\n1 Treasure\nToken:\n1 Clue\nAttractions\n1 Bounce House\nStickers\n1 Sticker\nPlanes\n1 Plane\nSchemes\n1 Scheme\n\n4 Lightning Bolt\n");

        Assert.Equal(["24|Mainboard|4|Lightning Bolt|nil|nil|nil|"], Describe(result));
        Assert.Equal(
            [
                "1:metadata", "3:comment", "4:comment", "5:comment", "6:metadata", "7:metadata", "8:metadata", "9:metadata",
                "10:metadata", "11:ignored_section", "12:ignored_section", "13:ignored_section", "14:ignored_section",
                "15:ignored_section", "16:ignored_section", "17:ignored_section", "18:ignored_section", "19:ignored_section",
                "20:ignored_section", "21:ignored_section", "22:ignored_section"
            ],
            result.IgnoredLines.Select(static line => $"{line.LineNumber}:{line.Reason}"));
    }

    [Fact]
    public void IgnoredSectionHeaderFoldsTheKelvinSignAsElixirDowncaseDoes()
    {
        var result = Parse("TO\u212AENS\n1 Food\n");

        Assert.Empty(result.Rows);
        Assert.Equal(["ignored_section", "ignored_section"], result.IgnoredLines.Select(static line => line.Reason));
    }

    [Theory]
    [InlineData("Name")]
    [InlineData("named: x")]
    [InlineData("NAME\u00A0: z")]
    public void MetadataNeedsAKnownKeyAndAsciiSpaceBeforeTheColon(string line)
    {
        Assert.Equal(["invalid_line@1"], Codes(Parse(line)));
    }

    // Baseline scenario: Blank line ends a temporary section

    [Theory]
    [InlineData("Commander", "Commander")]
    [InlineData("Companion", "Sideboard")]
    [InlineData("Tokens", null)]
    public void BlankLineEndsATemporarySection(string header, string? before)
    {
        var result = Parse($"{header}\n1 Before\n\n1 After\n");

        Assert.Equal(
            before is { } section ? [Enum.Parse<DeckSection>(section), DeckSection.Mainboard] : [DeckSection.Mainboard],
            result.Rows.Select(static row => row.Section));
    }

    [Theory]
    [InlineData("Sideboard", "Sideboard")]
    [InlineData("Maybeboard", "Maybeboard")]
    public void BlankLineKeepsAPersistentSection(string header, string sectionName)
    {
        var section = Enum.Parse<DeckSection>(sectionName);
        Assert.Equal([section, section], Parse($"{header}\n1 Before\n\n1 After\n").Rows.Select(static row => row.Section));
    }

    [Fact]
    public void WhitespaceOnlyLinesAreBlankButU180EIsNot()
    {
        var result = Parse("Commander\n1 A\n\u00A0\n1 B\nCommander\n1 C\n\u180E\n1 D\n");

        Assert.Equal(
            [DeckSection.Commander, DeckSection.Mainboard, DeckSection.Commander, DeckSection.Commander],
            result.Rows.Select(static row => row.Section));
        Assert.Equal(["invalid_line@7"], Codes(result));
    }

    // Baseline scenario: Invalid or excessive text is rejected

    [Fact]
    public void InvalidUtf8IsAnIncompleteParseWithNoSourceText()
    {
        var result = ParseCorpus("encoding/invalid-with-crlf.bin");

        Assert.False(result.IsValid);
        Assert.Null(result.SourceText);
        Assert.Equal(["invalid_encoding"], Codes(result));
        // Phoenix hashes the newline-normalized bytes even when they are not text.
        byte[] normalized = [.. "1 Island\n"u8, 0xFF, (byte)'\n', (byte)'\n'];
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(normalized)), result.SourceHash);
    }

    [Theory]
    [InlineData("encoding/invalid-lone-continuation.bin")]
    [InlineData("encoding/invalid-overlong.bin")]
    [InlineData("encoding/invalid-surrogate.bin")]
    [InlineData("encoding/invalid-truncated-at-end.bin")]
    [InlineData("encoding/invalid-beyond-max.bin")]
    [InlineData("encoding/invalid-latin1.bin")]
    public void EveryInvalidUtf8ShapeIsInvalidEncoding(string file)
    {
        var result = ParseCorpus(file);

        Assert.Null(result.SourceText);
        Assert.Equal(["invalid_encoding"], Codes(result));
    }

    [Fact]
    public void NoncharactersAndNulAreValidUtf8()
    {
        Assert.True(ParseCorpus("encoding/valid-noncharacter.txt").IsValid);
        Assert.Equal("Is\0land", Assert.Single(ParseCorpus("encoding/nul-byte.txt").Rows).Name);
    }

    [Fact]
    public void ByteLimitIsCheckedOnRawInputBeforeEncoding()
    {
        var exact = ParseCorpus("limits/bytes-exactly-128000.txt");
        var over = ParseCorpus("limits/bytes-128001.txt");
        var overAndInvalid = ParseCorpus("limits/bytes-128001-invalid-utf8.bin");

        Assert.True(exact.IsValid);
        Assert.Equal(1_000, exact.Rows.Count);
        Assert.Equal(["input_too_large"], Codes(over));
        Assert.NotNull(over.SourceText);
        Assert.Equal(["input_too_large"], Codes(overAndInvalid));
        Assert.Null(overAndInvalid.SourceText);
    }

    [Fact]
    public void LineLimitCountsTheEmptyLineAfterATrailingNewline()
    {
        var exact = ParseCorpus("limits/lines-1000-no-trailing-newline.txt");
        var trailing = ParseCorpus("limits/lines-1000-trailing-newline.txt");
        var crlf = ParseCorpus("limits/lines-1000-crlf-trailing.txt");

        Assert.True(exact.IsValid);
        Assert.Equal(1_000, exact.Rows.Count);
        Assert.False(trailing.IsValid);
        Assert.Equal(1_000, trailing.Rows.Count);
        Assert.Equal(["too_many_lines"], Codes(trailing));
        Assert.Equal("Deck import is limited to 1000 lines.", trailing.Issues[0].Message);
        Assert.Equal(["too_many_lines"], Codes(crlf));
    }

    [Fact]
    public void LineLimitIssueComesFirstAndLinesPastTheLimitAreNotParsed()
    {
        var result = ParseCorpus("limits/lines-1002-with-invalid.txt");

        Assert.Equal(["too_many_lines", "invalid_line@5"], Codes(result));
        Assert.Equal(999, result.Rows.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n   \n")]
    [InlineData("# comment\nSideboard\nName: Deck\n")]
    public void NoCardRowsIsInvalidWithoutAnIssue(string text)
    {
        var result = Parse(text);

        Assert.False(result.IsValid);
        Assert.Empty(result.Rows);
        Assert.Empty(result.Issues);
        Assert.Empty(result.TouchedSections);
    }

    [Theory]
    [InlineData("0 Island")]
    [InlineData("00 Island")]
    [InlineData("4")]
    [InlineData("4x")]
    [InlineData("x4 Island")]
    [InlineData("+1 Island")]
    [InlineData("1.5 Island")]
    [InlineData("1 *F*")]
    [InlineData("1 ^only^")]
    [InlineData("4xShock")]
    [InlineData("* * 1 Swamp")]
    public void NonGrammarLinesAreInvalidLineIssues(string line)
    {
        var result = Parse($"1 Island\n{line}\n");

        Assert.False(result.IsValid);
        Assert.Single(result.Rows);
        var issue = Assert.Single(result.Issues);
        Assert.Equal("invalid_line", issue.Code);
        Assert.Equal(2, issue.LineNumber);
        Assert.Equal(line, issue.RawLine);
    }

    [Theory]
    [InlineData("4 x", "x")]
    [InlineData("4 X Y", "Y")]
    [InlineData("1 x x Bolt", "x Bolt")]
    [InlineData("-1 Island", "Island")]
    [InlineData("007 Island", "Island")]
    [InlineData("1\tIsland", "Island")]
    [InlineData("1\vIsland", "Island")]
    [InlineData("-  2   Island", "Island")]
    public void QuantityMarkerBacktracksAsPhoenixsPatternDoes(string line, string name)
    {
        Assert.Equal(name, Assert.Single(Parse(line).Rows).Name);
    }

    // Baseline scenario: CSV input is submitted

    [Theory]
    [InlineData("Quantity,Name\n4,Lightning Bolt\n")]
    [InlineData("\n  \n\tCard,Qty\n1,Island\n")]
    [InlineData("Name: Burn, Again\n4 Lightning Bolt\n")]
    [InlineData("NAME,\u212A\n4 Island\n")]
    [InlineData("\uFEFFquantity,name\n4,Island\n")]
    public void CsvInputIsReportedUnsupported(string text)
    {
        var result = Parse(text);

        Assert.False(result.IsValid);
        Assert.Equal(["unsupported_format"], Codes(result));
        Assert.Equal("CSV deck imports are not supported in this import flow.", result.Issues[0].Message);
    }

    [Theory]
    [InlineData("Total,Value\n4,Lightning Bolt\n")]
    [InlineData("1 Niv-Mizzet, Parun\n")]
    [InlineData("QUANT\u0130TY,x\n4 Island\n")]
    public void CommaWithoutAKeywordIsNotCsv(string text)
    {
        Assert.DoesNotContain("unsupported_format", Codes(Parse(text)));
    }

    [Theory]
    [InlineData("deck.csv")]
    [InlineData("deck.dek")]
    public void UploadedCsvAndDekFilesAreRejectedByName(string name)
    {
        Assert.False(DeckImportUploadName.IsSupported(name));
    }

    // Baseline scenario: Structured DEK input is submitted

    [Theory]
    [InlineData("<?xml version=\"1.0\"?>\n<Deck/>\n")]
    [InlineData("4 Lightning Bolt\n<cards>\n")]
    [InlineData("<DECK>\n")]
    [InlineData("<DEC\u212A>\n")]
    [InlineData("Quantity,Name\n<Deck>\n")]
    public void StructuredDekInputIsReportedUnsupported(string text)
    {
        var result = Parse(text);

        Assert.False(result.IsValid);
        Assert.Equal(["unsupported_format"], Codes(result));
    }

    [Fact]
    public void CsvGuardRunsBeforeTheDekGuard()
    {
        Assert.Equal("CSV deck imports are not supported in this import flow.", Parse("Quantity,Name\n<Deck>\n").Issues[0].Message);
        Assert.Equal("MTGO .dek deck imports are not supported in this import flow.", Parse("<?xml?>\n").Issues[0].Message);
    }

    [Theory]
    [InlineData("formats/dek-combining-marks-before-marker.txt", true)]
    [InlineData("formats/dek-combining-marks-past-marker.txt", false)]
    [InlineData("formats/dek-emoji-graphemes-before-marker.txt", true)]
    [InlineData("formats/dek-marker-at-grapheme-2000.txt", true)]
    [InlineData("formats/dek-marker-split-at-boundary.txt", false)]
    [InlineData("formats/dek-marker-after-2000-graphemes.txt", false)]
    public void DekSniffingCountsGraphemeClusters(string file, bool dek)
    {
        Assert.Equal(dek, Codes(ParseCorpus(file)).SequenceEqual(["unsupported_format"]));
    }

    // Baseline scenario: Deck URL is submitted

    [Fact]
    public void DeckUrlIsAnInvalidLineWithoutAnyRequest()
    {
        var result = Parse("https://www.moxfield.com/decks/abcdef\n");

        Assert.False(result.IsValid);
        Assert.Empty(result.Rows);
        Assert.Equal(["invalid_line@1"], Codes(result));
    }

    // Decision 6 pinned details

    [Fact]
    public void ByteOrderMarkIsStrippedPerLineOnce()
    {
        var later = Parse("1 Island\n\uFEFF2 Forest\n\uFEFFSideboard\n1 Negate\n");
        var doubled = Parse("\uFEFF\uFEFF1 Island\n \uFEFF1 Forest\n\uFEFF 1 Plains\n");

        Assert.True(later.IsValid);
        Assert.Equal(["1|Mainboard|1|Island|nil|nil|nil|", "2|Mainboard|2|Forest|nil|nil|nil|", "4|Sideboard|1|Negate|nil|nil|nil|"], Describe(later));
        Assert.Equal("\uFEFF2 Forest", later.Rows[1].RawLine);
        Assert.Equal(["invalid_line@1", "invalid_line@2"], Codes(doubled));
        Assert.Equal("3|Mainboard|1|Plains|nil|nil|nil|", Describe(Assert.Single(doubled.Rows)));
    }

    [Fact]
    public void NewlinesAreNormalizedBeforeSplittingAndHashing()
    {
        var result = Parse("4 Lightning Bolt\r\n2 Island\r\rCommander\r1 Atraxa\r");

        Assert.Equal("4 Lightning Bolt\n2 Island\n\nCommander\n1 Atraxa\n", result.SourceText);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result.SourceText!))), result.SourceHash);
        Assert.Equal(["1|Mainboard|4|Lightning Bolt|nil|nil|nil|", "2|Mainboard|2|Island|nil|nil|nil|", "5|Commander|1|Atraxa|nil|nil|commander|"], Describe(result));
        Assert.Equal("2 Island", result.Rows[1].RawLine);
    }

    [Theory]
    [InlineData("4\u00A0Lightning Bolt")]
    [InlineData("-\u00A04 Island")]
    [InlineData("4\u3000Island")]
    [InlineData("4\u2009Island")]
    [InlineData("\uFF14 Lightning Bolt")]
    [InlineData("4\uFF14 Lightning Bolt")]
    [InlineData("\u0664 Island")]
    [InlineData("\u00B2 Island")]
    [InlineData("\u200B4 Island")]
    [InlineData("\u180E4 Island")]
    public void CardLinePatternUsesAsciiDigitsAndWhitespace(string line)
    {
        Assert.Equal(["invalid_line@1"], Codes(Parse(line)));
    }

    [Theory]
    [InlineData("4 Island\u00A0(M10)\u00A0146", "Island|M10|146")]
    [InlineData("4 Island\u180E(M10) 146", "Island|M10|146")]
    [InlineData("4 Island\u2003[M10]\u20031", "Island|M10|1")]
    [InlineData("4 Island (M10)\u2028146", "Island|M10|146")]
    [InlineData("4 Lightning\u00A0Bolt", "Lightning\u00A0Bolt|nil|nil")]
    [InlineData("4 Island\u180E", "Island\u180E|nil|nil")]
    [InlineData("4 Island (M10) \uFF11", "Island (M10) \uFF11|nil|nil")]
    public void PrintHintPatternsUseUnicodeWhitespace(string line, string expected)
    {
        var row = Assert.Single(Parse(line).Rows);

        Assert.Equal(expected, $"{row.Name}|{row.SetCode ?? "nil"}|{row.CollectorNumber ?? "nil"}");
    }

    [Fact]
    public void QuantitiesAreUnboundedAndRaiseNoIssue()
    {
        var result = ParseCorpus("quantities/boundaries.txt");

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(
            [
                new BigInteger(int.MaxValue),
                new BigInteger(int.MaxValue) + 1,
                BigInteger.Parse("123456789012345678901234567890", System.Globalization.CultureInfo.InvariantCulture),
                new BigInteger(long.MaxValue) + 1,
                new BigInteger(int.MaxValue) + 1,
                BigInteger.One
            ],
            result.Rows.Select(static row => row.Quantity));
    }

    [Fact]
    public void SetWithoutCollectorIsARowWarningBeforeTheCompanionWarning()
    {
        var result = Parse("Companion\n1 Lurrus of the Dream-Den (IKO)\n1 Sol Ring (C21)\n\n1 Sol Ring (C21)\n");

        Assert.True(result.IsValid);
        Assert.Empty(result.Issues);
        Assert.Equal(
            [
                "2|Sideboard|1|Lurrus of the Dream-Den|IKO|nil|nil|set_without_collector,companion_as_sideboard",
                "3|Sideboard|1|Sol Ring|C21|nil|nil|set_without_collector,companion_as_sideboard",
                "5|Mainboard|1|Sol Ring|C21|nil|nil|set_without_collector"
            ],
            Describe(result));
    }

    [Theory]
    [InlineData("1 Sol Ring [Ramp]", "Sol Ring")]
    [InlineData("1 Sol Ring [Ramp] [Draw]", "Sol Ring [Ramp]")]
    [InlineData("1 Sol Ring [Ramp] (C21) 263", "Sol Ring")]
    [InlineData("1 [Ramp]", "[Ramp]")]
    [InlineData("1 Sol Ring []", "Sol Ring []")]
    [InlineData("1 Sol Ring\u180E[Ramp]", "Sol Ring")]
    [InlineData("1 Sol Ring *F* [Ramp]", "Sol Ring")]
    [InlineData("1 Sol Ring ^x*F*y^", "Sol Ring")]
    [InlineData("1 Sol Ring **F**", "Sol Ring **")]
    [InlineData("1 Sol Ring ^a^b^", "Sol Ring b^")]
    [InlineData("1 Sol^a^Ring", "SolRing")]
    public void AdornmentsAndCategoriesAreStrippedAsPhoenixDoes(string line, string name)
    {
        Assert.Equal(name, Assert.Single(Parse(line).Rows).Name);
    }

    [Fact]
    public void PathologicalWhitespaceRunParsesInLinearTime()
    {
        // Phoenix's PCRE2 stops at Erlang's match limit on runs of roughly 4,500 or more and
        // reports invalid_line; the target's linear-time engine parses the row.
        var line = "1 Sol" + new string(' ', 127_000) + "Ring (C21) 263";
        var stopwatch = Stopwatch.StartNew();

        var result = Parse(line);

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"took {stopwatch.Elapsed}");
        Assert.Equal("C21", Assert.Single(result.Rows).SetCode);
    }

    // Elixir string semantics

    [Fact]
    public void ElixirTrimRemovesUnicodeWhiteSpaceExceptMongolianVowelSeparator()
    {
        Assert.Equal("a", DeckImportElixirText.Trim("\u00A0\u2028\u3000\u0085a\t\v\u202F"));
        Assert.Equal("\u180Ea\u200B", DeckImportElixirText.Trim(" \u180Ea\u200B "));
        Assert.Equal("\uFEFFa", DeckImportElixirText.Trim("\uFEFFa"));
    }

    [Fact]
    public void ElixirDowncaseUsesFullMappingForDottedCapitalI()
    {
        Assert.Equal("i\u0307", DeckImportElixirText.Downcase("\u0130"));
        Assert.Equal("k", DeckImportElixirText.Downcase("\u212A"));
        Assert.Equal("\u03C3\u03B1\u03C3", DeckImportElixirText.Downcase("\u03A3\u0391\u03A3"));
        Assert.Equal("\U00010428", DeckImportElixirText.Downcase("\U00010400"));
    }

    [Fact]
    public void GraphemeSliceCountsTextElements()
    {
        Assert.Equal("e\u0301\U0001F468\u200D\U0001F469", DeckImportElixirText.SliceGraphemes("e\u0301\U0001F468\u200D\U0001F469x", 2));
        Assert.Equal("ab", DeckImportElixirText.SliceGraphemes("ab", 5));
    }

    // Upload extension check

    [Theory]
    [InlineData("deck.txt", true)]
    [InlineData("deck.TXT", true)]
    [InlineData("deck.Dec", true)]
    [InlineData("deck.deck", true)]
    [InlineData("deck.LIST", true)]
    [InlineData("archive.csv.txt", true)]
    [InlineData("..txt", true)]
    [InlineData("deck.DEC\u212A", true)]
    [InlineData("dir.d\\deck.txt", true)]
    [InlineData(".txt", false)]
    [InlineData("folder/.txt", false)]
    [InlineData("deck.txt/", false)]
    [InlineData("deck", false)]
    [InlineData("deck.", false)]
    [InlineData("deck.text", false)]
    [InlineData("deck.l\u0130st", false)]
    [InlineData("deck.csv", false)]
    [InlineData("deck.dek", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void UploadNamesNeedASupportedExtensionAsPathExtnameGivesIt(string? name, bool supported)
    {
        Assert.Equal(supported, DeckImportUploadName.IsSupported(name));
    }

    [Theory]
    [InlineData("foo.txt", ".txt")]
    [InlineData(".txt", "")]
    [InlineData("foo.", ".")]
    [InlineData("..txt", ".txt")]
    [InlineData("dir.d/foo", "")]
    [InlineData("foo.txt/", "")]
    [InlineData("foo. txt", ". txt")]
    [InlineData("foo/.txt", "")]
    [InlineData("a//b.txt", ".txt")]
    [InlineData(".", "")]
    [InlineData("", "")]
    public void ExtensionMatchesElixirPathExtname(string name, string extension)
    {
        Assert.Equal(extension, DeckImportUploadName.Extension(name));
    }
}
