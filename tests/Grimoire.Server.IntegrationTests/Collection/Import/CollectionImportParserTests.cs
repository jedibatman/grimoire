using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Import.Csv;
using Grimoire.Server.Features.Collection.Internal.Import.ManaBox;
using Grimoire.Server.IntegrationTests.Persistence;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// Decoding, file-level checks, ManaBox header recognition, and field mapping (design
/// Decisions 1, 3, and 5) over the committed ManaBox fixtures. No database.
/// </summary>
public sealed class CollectionImportParserTests
{
    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price,Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static byte[] Fixture(params string[] path) =>
        File.ReadAllBytes(PostgreSqlFixture.FixturePath(["collection", "manabox", .. path]));

    private static CollectionImportParse Parse(string text) => CollectionImportParser.Parse(Encoding.UTF8.GetBytes(text));

    private static string Row(
        string foil = "normal",
        string quantity = "1",
        string condition = "near_mint",
        string language = "en",
        string misprint = "false",
        string altered = "false",
        string signed = "false",
        string proxy = "false") =>
        $"Lightning Bolt,STA,Strixhaven Mystical Archive,105,{foil},rare,{quantity},1,b14fae63-2e82-49c1-8e62-d84a65f27479,1.00,{misprint},{altered},{signed},{condition},{language},{proxy},USD,2026-11-30";

    private static ManaBoxMappedRow MapOne(string row) =>
        Assert.Single(Parse($"{Header}\n{row}\n").Rows);

    // Headers

    [Theory]
    [InlineData("collection-export.csv", 5)]
    [InlineData("list-export.csv", 2)]
    [InlineData("older-export.csv", 2)]
    public void EachManaBoxHeaderIsReadByName(string file, int rows)
    {
        var parse = CollectionImportParser.Parse(Fixture(file));

        Assert.Null(parse.FileProblem);
        Assert.Equal(rows, parse.Rows.Count);
        Assert.All(parse.Rows, static row => Assert.Null(row.ErrorCode));
    }

    [Fact]
    public void ABinderExportReadsTheCardColumnsNotTheBinderOnes()
    {
        var rows = CollectionImportParser.Parse(Fixture("collection-export.csv")).Rows;

        Assert.Equal(
            ["2|Lightning Bolt|STA|105|2|foil|near_mint", "3|Snapcaster Mage|INR|478|1|nonfoil|light_played",
             "4|Fire // Ice|UMA|225|3|foil|moderately_played", "5|Delver of Secrets // Insectile Aberration|SLD|2367|1|nonfoil|mint",
             "6|Zilortha, Strength Incarnate|IKO|275|1|nonfoil|damaged"],
            rows.Select(static row => $"{row.LineNumber}|{row.Name}|{row.SetCode}|{row.CollectorNumber}|{row.Copies}|{row.Finish}|{row.Condition}"));
    }

    [Fact]
    public void ADragonShieldExportIsUnsupportedAndNamesTheMissingColumns()
    {
        var parse = CollectionImportParser.Parse(Fixture("malformed", "dragon-shield.csv"));

        var problem = Assert.IsType<CollectionImportIssue>(parse.FileProblem);
        Assert.Equal(CollectionImportIssues.UnsupportedCsvHeader, problem.Code);
        Assert.Equal("Name, Collector number, Foil, Scryfall ID", problem.Details["missing"]);
        Assert.Equal(string.Empty, problem.Details["duplicated"]);
        Assert.Empty(parse.Rows);
    }

    [Fact]
    public void ARepeatedRequiredColumnIsUnsupported()
    {
        var problem = CollectionImportParser.Parse(Fixture("malformed", "duplicate-column.csv")).FileProblem!;

        Assert.Equal(CollectionImportIssues.UnsupportedCsvHeader, problem.Code);
        Assert.Equal("Quantity", problem.Details["duplicated"]);
        Assert.Equal(string.Empty, problem.Details["missing"]);
    }

    [Fact]
    public void HeaderNamesAreTrimmedAndCaseInsensitiveAndOrderFree()
    {
        var parse = Parse(" scryfall id ,QUANTITY,foil,collector NUMBER,Set Code,name\nb14fae63-2e82-49c1-8e62-d84a65f27479,2,foil,105,STA,Lightning Bolt\n");

        var row = Assert.Single(parse.Rows);
        Assert.Equal(("Lightning Bolt", "STA", "105", 2, "foil", "near_mint"), (row.Name, row.SetCode, row.CollectorNumber, row.Copies, row.Finish, row.Condition));
    }

    [Fact]
    public void ARepeatedOptionalColumnUsesItsFirstOccurrence()
    {
        var parse = Parse("Name,Set code,Collector number,Quantity,Foil,Scryfall ID,Condition,Condition\nBolt,STA,105,1,normal,,good,mint\n");

        Assert.Equal("moderately_played", Assert.Single(parse.Rows).Condition);
    }

    // File-level problems, in order

    [Fact]
    public void AFileOverTwoMebibytesIsTooLargeBeforeAnythingElse()
    {
        var bytes = new byte[CollectionImportParser.MaximumFileBytes + 1];
        bytes.AsSpan().Fill(0xFF);

        var parse = CollectionImportParser.Parse(bytes);

        Assert.Equal(CollectionImportIssues.FileTooLarge, parse.FileProblem!.Code);
        Assert.Null(parse.SourceText);
    }

    [Fact]
    public void AFileOfExactlyTwoMebibytesIsRead()
    {
        var body = $"{Header}\n{Row()}\n";
        var padding = new string(' ', CollectionImportParser.MaximumFileBytes - Encoding.UTF8.GetByteCount(body));

        var parse = Parse(body + padding);

        Assert.Null(parse.FileProblem);
    }

    [Fact]
    public void BytesThatAreNotUtf8AreInvalidEncodingWithNoSourceText()
    {
        var parse = CollectionImportParser.Parse([.. Encoding.UTF8.GetBytes($"{Header}\n"), 0xC3, 0x28]);

        Assert.Equal(CollectionImportIssues.InvalidEncoding, parse.FileProblem!.Code);
        Assert.Null(parse.SourceText);
        Assert.Matches("^[0-9a-f]{64}$", parse.SourceHash);
    }

    [Theory]
    [InlineData('\u0000')]
    [InlineData('\u0007')]
    [InlineData('\u001F')]
    [InlineData('\u007F')]
    [InlineData('\u0085')]
    public void AControlCharacterIsInvalidEncoding(char control)
    {
        var parse = Parse($"{Header}\n{Row()}{control}\n");

        Assert.Equal(CollectionImportIssues.InvalidEncoding, parse.FileProblem!.Code);
        Assert.NotNull(parse.SourceText);
    }

    [Fact]
    public void TabsAndLineBreaksAreNotControlProblems()
    {
        Assert.Null(Parse($"{Header}\r\n{Row()}\t\r\n").FileProblem);
    }

    [Fact]
    public void AnUnterminatedQuoteIsMalformedCsvBeforeTheHeaderCheck()
    {
        Assert.Equal(CollectionImportIssues.MalformedCsv, CollectionImportParser.Parse(Fixture("malformed", "unterminated-quote.csv")).FileProblem!.Code);
        Assert.Equal(CollectionImportIssues.MalformedCsv, Parse("Folder Name,Quantity\n\"open").FileProblem!.Code);
    }

    [Fact]
    public void AnUnterminatedQuoteAfterTheRowLimitIsStillMalformedCsv()
    {
        var rows = string.Concat(Enumerable.Repeat($"{Row()}\n", CollectionImportParser.MaximumDataRecords + 5));

        Assert.Equal(CollectionImportIssues.MalformedCsv, Parse($"{Header}\n{rows}\"open").FileProblem!.Code);
    }

    [Fact]
    public void MoreThanTenThousandRecordsIsTooManyRows()
    {
        var limit = string.Concat(Enumerable.Repeat($"{Row()}\n", CollectionImportParser.MaximumDataRecords));

        Assert.Null(Parse($"{Header}\n{limit}").FileProblem);
        Assert.Equal(CollectionImportIssues.TooManyRows, Parse($"{Header}\n{limit}{Row()}\n").FileProblem!.Code);
    }

    [Fact]
    public void TheHeaderCheckComesBeforeTheRowLimit()
    {
        var rows = string.Concat(Enumerable.Repeat("a,b\n", CollectionImportParser.MaximumDataRecords + 1));

        Assert.Equal(CollectionImportIssues.UnsupportedCsvHeader, Parse($"a,b\n{rows}").FileProblem!.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n\n")]
    public void AFileWithNoRecordsIsEmpty(string text)
    {
        Assert.Equal(CollectionImportIssues.EmptyImport, Parse(text).FileProblem!.Code);
    }

    [Fact]
    public void AHeaderWithNoDataRecordIsEmpty()
    {
        Assert.Equal(CollectionImportIssues.EmptyImport, CollectionImportParser.Parse(Fixture("malformed", "header-only.csv")).FileProblem!.Code);
    }

    // Source text and hash

    [Fact]
    public void TheSourceTextAndHashAreNewlineNormalized()
    {
        var crlf = Parse($"{Header}\r\n{Row()}\r\n");
        var cr = Parse($"{Header}\r{Row()}\r");
        var lf = Parse($"{Header}\n{Row()}\n");

        Assert.Equal($"{Header}\n{Row()}\n", crlf.SourceText);
        Assert.Equal(lf.SourceHash, crlf.SourceHash);
        Assert.Equal(lf.SourceHash, cr.SourceHash);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Header}\n{Row()}\n"))), lf.SourceHash);
    }

    [Fact]
    public void ReparsingTheSourceTextGivesTheSameParse()
    {
        var first = CollectionImportParser.Parse(Fixture("collection-export.csv"));
        var again = CollectionImportParser.Parse(first.SourceText!);

        Assert.Equal(first.SourceHash, again.SourceHash);
        Assert.Equal(first.SourceText, again.SourceText);
        Assert.Equal(first.Rows.Select(static row => row.LineNumber), again.Rows.Select(static row => row.LineNumber));
    }

    [Fact]
    public void AFileStartingWithAByteOrderMarkIsReadAndRoundTrips()
    {
        var first = CollectionImportParser.Parse([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes($"{Header}\r\n{Row()}\r\n")]);
        var again = CollectionImportParser.Parse(first.SourceText!);

        Assert.Null(first.FileProblem);
        Assert.Equal(2, Assert.Single(first.Rows).LineNumber);
        Assert.StartsWith("﻿", first.SourceText, StringComparison.Ordinal);
        Assert.Equal(first.SourceHash, again.SourceHash);
        Assert.Equal(first.SourceText, again.SourceText);
    }

    [Fact]
    public void SourceTextOverTheLimitWithALoneSurrogateIsTooLarge()
    {
        var parse = CollectionImportParser.Parse(new string('a', CollectionImportParser.MaximumFileBytes) + "\uD800");

        Assert.Equal(CollectionImportIssues.FileTooLarge, parse.FileProblem!.Code);
    }

    [Fact]
    public void SourceTextWithALoneSurrogateIsInvalidEncoding()
    {
        var parse = CollectionImportParser.Parse($"{Header}\n\uD800\n");

        Assert.Equal(CollectionImportIssues.InvalidEncoding, parse.FileProblem!.Code);
        Assert.Null(parse.SourceText);
    }

    // Field mapping

    [Theory]
    [InlineData("normal", "nonfoil")]
    [InlineData("", "nonfoil")]
    [InlineData(" Foil ", "foil")]
    [InlineData("ETCHED", "etched")]
    public void FoilValuesMapToFinishes(string foil, string finish)
    {
        Assert.Equal(finish, MapOne(Row(foil: foil)).Finish);
    }

    [Theory]
    [InlineData("holo")]
    [InlineData("nonfoil")]
    [InlineData("true")]
    public void AnUnknownFoilValueIsInvalidFinish(string foil)
    {
        Assert.Equal(CollectionImportIssues.InvalidFinish, MapOne(Row(foil: foil)).ErrorCode);
    }

    [Theory]
    [InlineData("mint", "mint")]
    [InlineData("near_mint", "near_mint")]
    [InlineData("excellent", "light_played")]
    [InlineData("good", "moderately_played")]
    [InlineData("light_played", "heavily_played")]
    [InlineData("played", "damaged")]
    [InlineData("poor", "damaged")]
    [InlineData(" Near_Mint ", "near_mint")]
    [InlineData("", "near_mint")]
    public void CardmarketGradesMapByScale(string value, string condition)
    {
        Assert.Equal(condition, MapOne(Row(condition: value)).Condition);
    }

    [Fact]
    public void AnAbsentConditionColumnMapsToNearMint()
    {
        var parse = Parse("Name,Set code,Collector number,Quantity,Foil,Scryfall ID\nBolt,STA,105,1,normal,\n");

        Assert.Equal("near_mint", Assert.Single(parse.Rows).Condition);
    }

    [Theory]
    [InlineData("near mint")]
    [InlineData("NM")]
    [InlineData("damaged")]
    public void AnUnknownConditionIsInvalidCondition(string value)
    {
        Assert.Equal(CollectionImportIssues.InvalidCondition, MapOne(Row(condition: value)).ErrorCode);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("5000", 5000)]
    [InlineData(" 12 ", 12)]
    [InlineData("007", 7)]
    public void AQuantityFromOneToFiveThousandMaps(string value, int copies)
    {
        Assert.Equal(copies, MapOne(Row(quantity: value)).Copies);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("5001")]
    [InlineData("-1")]
    [InlineData("1.0")]
    [InlineData("")]
    [InlineData("99999999999999999999")]
    [InlineData("１")]
    public void AnyOtherQuantityIsInvalid(string value)
    {
        Assert.Equal(CollectionImportIssues.InvalidQuantity, MapOne(Row(quantity: value)).ErrorCode);
    }

    [Fact]
    public void RowErrorsAreCheckedInOrder()
    {
        Assert.Equal(CollectionImportIssues.InvalidQuantity, MapOne(Row(quantity: "0", foil: "holo", condition: "NM")).ErrorCode);
        Assert.Equal(CollectionImportIssues.InvalidFinish, MapOne(Row(foil: "holo", condition: "NM")).ErrorCode);
        Assert.Equal(CollectionImportIssues.MalformedRow, MapOne("Lightning Bolt,STA,x,105,holo,rare,0").ErrorCode);
    }

    [Fact]
    public void AFieldCountMismatchIsAMalformedRowThatKeepsItsLine()
    {
        var rows = CollectionImportParser.Parse(Fixture("row-errors.csv")).Rows;

        Assert.Equal(
            ["2:malformed_row", "3:invalid_quantity", "4:invalid_finish", "5:invalid_condition"],
            rows.Where(static row => row.ErrorCode is not null).Select(static row => $"{row.LineNumber}:{row.ErrorCode}"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("en")]
    [InlineData("EN")]
    public void EnglishOrBlankLanguageHasNoWarning(string language)
    {
        Assert.Empty(MapOne(Row(language: language)).Warnings);
    }

    [Fact]
    public void AnotherLanguageWarnsWithTheLanguage()
    {
        var warning = Assert.Single(MapOne(Row(language: "de")).Warnings);

        Assert.Equal((CollectionImportIssueSeverity.Warning, CollectionImportIssues.LanguageNotRecorded, 2), (warning.Severity, warning.Code, warning.LineNumber));
        Assert.Equal("de", warning.Details["language"]);
    }

    [Fact]
    public void TrueFlagsWarnOnceNamingEachAttributeInOrder()
    {
        var warning = Assert.Single(MapOne(Row(proxy: "true", signed: "TRUE", misprint: "true", altered: "false")).Warnings);

        Assert.Equal(CollectionImportIssues.AttributeNotRecorded, warning.Code);
        Assert.Equal("Misprint, Signed, Proxy", warning.Details["attributes"]);
    }

    [Fact]
    public void FlaggedFixtureRowsWarn()
    {
        var rows = CollectionImportParser.Parse(Fixture("flagged-rows.csv")).Rows;

        Assert.Equal(["Misprint", "Altered, Signed, Proxy"], rows.Select(static row => Assert.Single(row.Warnings).Details["attributes"]));
    }

    [Fact]
    public void ARowWithAMappingErrorCarriesNoWarnings()
    {
        Assert.Empty(MapOne(Row(quantity: "0", language: "de", signed: "true")).Warnings);
    }

    [Fact]
    public void TheMapperReadsSourceFieldsAsWritten()
    {
        var header = Assert.IsType<ManaBoxHeaderRecognition.Supported>(ManaBoxHeader.Recognize(Header.Split(','))).Header;

        var row = ManaBoxFieldMapping.Map(header, new CollectionCsvRecord(7, [.. Row().Split(',')]));

        Assert.Equal((7, "Lightning Bolt", "STA", "105", "b14fae63-2e82-49c1-8e62-d84a65f27479"), (row.LineNumber, row.Name, row.SetCode, row.CollectorNumber, row.ScryfallId));
    }
}
