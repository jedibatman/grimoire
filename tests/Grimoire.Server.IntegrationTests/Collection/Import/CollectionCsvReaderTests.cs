using System.Diagnostics;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Import.Csv;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>The import's RFC 4180 reader (design Decision 2). No database.</summary>
public sealed class CollectionCsvReaderTests
{
    private static (List<CollectionCsvRecord> Records, int? Unterminated) ReadAll(string text)
    {
        var reader = new CollectionCsvReader(text);
        var records = new List<CollectionCsvRecord>();
        while (reader.TryRead(out var record))
        {
            records.Add(record);
        }

        return (records, reader.UnterminatedQuoteLine);
    }

    private static string[] Describe(IEnumerable<CollectionCsvRecord> records) =>
        [.. records.Select(static record => $"{record.LineNumber}:{string.Join("|", record.Fields)}")];

    [Fact]
    public void PlainFieldsSplitOnCommas()
    {
        var (records, unterminated) = ReadAll("a,b,c\n1,2,3");

        Assert.Equal(["1:a|b|c", "2:1|2|3"], Describe(records));
        Assert.Null(unterminated);
    }

    [Fact]
    public void AQuotedFieldKeepsCommasAndDoubledQuotes()
    {
        var (records, _) = ReadAll("\"Zilortha, \"\"Strength\"\" Incarnate\",IKO\n");

        Assert.Equal(["Zilortha, \"Strength\" Incarnate", "IKO"], Assert.Single(records).Fields);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void EachRecordEndCountsOneLine(string end)
    {
        var (records, _) = ReadAll($"a,b{end}c,d{end}e,f{end}");

        Assert.Equal(["1:a|b", "2:c|d", "3:e|f"], Describe(records));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void AQuotedLineBreakStaysInTheFieldAndAdvancesTheLine(string end)
    {
        var (records, _) = ReadAll($"\"two{end}lines\",x{end}next,y");

        Assert.Equal([$"two{end}lines", "x"], records[0].Fields);
        Assert.Equal(1, records[0].LineNumber);
        Assert.Equal(3, records[1].LineNumber);
    }

    [Fact]
    public void ALeadingByteOrderMarkIsIgnored()
    {
        var (records, _) = ReadAll("﻿Name,Quantity\nBolt,1");

        Assert.Equal(["1:Name|Quantity", "2:Bolt|1"], Describe(records));
    }

    [Fact]
    public void BlankRecordsAreSkippedButCountLines()
    {
        var (records, _) = ReadAll("\n\na,b\n\r\n\nc,d\n\n");

        Assert.Equal(["3:a|b", "6:c|d"], Describe(records));
    }

    [Fact]
    public void ARecordOfEmptyFieldsIsNotBlank()
    {
        var (records, _) = ReadAll(",,\n");

        Assert.Equal(["", "", ""], Assert.Single(records).Fields);
    }

    [Fact]
    public void AnUnterminatedQuoteStopsTheReaderAtItsRecordsLine()
    {
        var (records, unterminated) = ReadAll("a,b\n1,2\n\"open,3\n4,5\n");

        Assert.Equal(["1:a|b", "2:1|2"], Describe(records));
        Assert.Equal(3, unterminated);
    }

    [Fact]
    public void AStrayQuoteAndTextAfterAClosingQuoteAreLiteral()
    {
        var (records, unterminated) = ReadAll("ab\"c,\"de\"f\n");

        Assert.Equal(["ab\"c", "def"], Assert.Single(records).Fields);
        Assert.Null(unterminated);
    }

    [Fact]
    public void FieldCountsAreReportedAsWritten()
    {
        var (records, _) = ReadAll("a,b,c\n1,2\n1,2,3,4\n");

        Assert.Equal([3, 2, 4], records.Select(static record => record.Fields.Count));
    }

    [Fact]
    public void AnEmptyTextHasNoRecords()
    {
        var (records, unterminated) = ReadAll(string.Empty);

        Assert.Empty(records);
        Assert.Null(unterminated);
    }

    [Theory]
    [InlineData("\"")]
    [InlineData(",")]
    [InlineData("\"\"")]
    [InlineData("\n")]
    [InlineData("a\"")]
    public void TwoMebibytesOfAdversarialInputReadInLinearTime(string unit)
    {
        var text = new StringBuilder(2_097_152).Insert(0, unit, 2_097_152 / unit.Length).ToString();
        var clock = Stopwatch.StartNew();

        var (records, _) = ReadAll(text);

        clock.Stop();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"{unit}: {clock.Elapsed}");
        Assert.True(records.Count <= text.Length);
    }
}
