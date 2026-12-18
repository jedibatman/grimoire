using System.Buffers;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Import.Csv;
using Grimoire.Server.Features.Collection.Internal.Import.ManaBox;
using Grimoire.Server.Features.Collection.Internal.Portability.ManaBoxCsv;

namespace Grimoire.Server.IntegrationTests.Collection.Portability;

/// <summary>
/// The ManaBox CSV export's bytes (design, ManaBox CSV Export): the header, each column's
/// value, the inverted condition mapping, the quoting, and the encoding, each read back through
/// the ManaBox CSV import's own parser and field mapping.
/// </summary>
public sealed class ManaBoxCsvWriterTests
{
    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static readonly Guid Print = Guid.Parse("B14FAE63-2E82-49C1-8E62-D84A65F27479");

    private static readonly DateTime Added = new(2026, 6, 1, 10, 0, 0, DateTimeKind.Unspecified);

    private static ManaBoxCsvRow Row(
        string name = "Lightning Bolt",
        string? setCode = "STA",
        string? setName = "Strixhaven Mystical Archive",
        string? collectorNumber = "105",
        string finish = "nonfoil",
        string? rarity = "rare",
        int quantity = 3,
        string condition = "near_mint") =>
        new(name, setCode, setName, collectorNumber, finish, rarity, quantity, Print, condition, Added);

    [Fact]
    public void TheHeaderLineIsTheListExportHeader()
    {
        Assert.Equal(Header + "\n", Text(ManaBoxCsvWriter.Write([])));
        Assert.Equal(Header, ManaBoxCsvWriter.Header);
    }

    /// <summary>Every column of one row: the stored values, the labels, the fixed values, and the empty columns.</summary>
    [Fact]
    public void ARowWritesEveryColumn()
    {
        Assert.Equal(
            Header + "\n" +
            "Lightning Bolt,STA,Strixhaven Mystical Archive,105,normal,rare,3,,b14fae63-2e82-49c1-8e62-d84a65f27479,," +
            "false,false,false,near_mint,en,false,,2026-06-01T10:00:00Z\n",
            Text(ManaBoxCsvWriter.Write([Row()])));
    }

    /// <summary>Each condition is written as the import's mapping inverted and reads back as itself.</summary>
    [Theory]
    [InlineData("mint", "mint")]
    [InlineData("near_mint", "near_mint")]
    [InlineData("light_played", "excellent")]
    [InlineData("moderately_played", "good")]
    [InlineData("heavily_played", "light_played")]
    [InlineData("damaged", "played")]
    public void EachConditionIsWrittenInvertedAndReadsBackAsItself(string condition, string written)
    {
        var (fields, mapped) = ReadBack(Row(condition: condition));

        Assert.Equal(written, fields[13]);
        Assert.Null(mapped.ErrorCode);
        Assert.Equal(condition, mapped.Condition);
    }

    [Theory]
    [InlineData("nonfoil", "normal")]
    [InlineData("foil", "foil")]
    [InlineData("etched", "etched")]
    public void EachFinishIsWrittenAsManaBoxsFoilAndReadsBackAsItself(string finish, string written)
    {
        var (fields, mapped) = ReadBack(Row(finish: finish));

        Assert.Equal(written, fields[4]);
        Assert.Equal(finish, mapped.Finish);
    }

    /// <summary>Language <c>en</c> and the four flags <c>false</c>, so the import warns about nothing.</summary>
    [Fact]
    public void LanguageAndFlagsReadBackWithNoWarning()
    {
        var (fields, mapped) = ReadBack(Row());

        Assert.Equal("en", fields[14]);
        Assert.Equal(["false", "false", "false", "false"], new[] { fields[10], fields[11], fields[12], fields[15] });
        Assert.Empty(mapped.Warnings);
        Assert.Equal(3, mapped.Copies);
        Assert.Equal("b14fae63-2e82-49c1-8e62-d84a65f27479", mapped.ScryfallId);
    }

    [Fact]
    public void AddedIsATimestamp()
    {
        var (fields, _) = ReadBack(Row());

        Assert.Equal("2026-06-01T10:00:00Z", fields[17]);
    }

    /// <summary>A print with no labels, or no rarity, leaves those cells empty; a null set code and collector number are empty.</summary>
    [Fact]
    public void AbsentLabelsAndNullsAreEmpty()
    {
        var (noLabels, _) = ReadBack(Row(setName: null, rarity: null));
        var (noRarity, _) = ReadBack(Row(rarity: null));
        var (nulls, mapped) = ReadBack(Row(setCode: null, collectorNumber: null));

        Assert.Equal((string.Empty, string.Empty), (noLabels[2], noLabels[5]));
        Assert.Equal(("Strixhaven Mystical Archive", string.Empty), (noRarity[2], noRarity[5]));
        Assert.Equal((string.Empty, string.Empty), (nulls[1], nulls[3]));
        Assert.Equal((string.Empty, string.Empty), (mapped.SetCode, mapped.CollectorNumber));
    }

    /// <summary>ManaBox ID, Purchase price, and Purchase price currency are always empty.</summary>
    [Fact]
    public void ColumnsGrimoireHasNoValueForAreEmpty()
    {
        var (fields, _) = ReadBack(Row());

        Assert.Equal([string.Empty, string.Empty, string.Empty], new[] { fields[7], fields[9], fields[16] });
    }

    /// <summary>
    /// A field holding a comma, a quote, or a line break is quoted with the quote doubled, and
    /// the import reads the name back: the same name, except that a carriage return reads back
    /// as a line feed, because the import turns every line break into a line feed.
    /// </summary>
    [Theory]
    [InlineData("Borrowing 100,000 Arrows", "\"Borrowing 100,000 Arrows\"", "Borrowing 100,000 Arrows")]
    [InlineData("\"Ach! Hans, Run!\"", "\"\"\"Ach! Hans, Run!\"\"\"", "\"Ach! Hans, Run!\"")]
    [InlineData("Line\nFeed", "\"Line\nFeed\"", "Line\nFeed")]
    [InlineData("Carriage\rReturn", "\"Carriage\rReturn\"", "Carriage\nReturn")]
    public void AFieldThatNeedsQuotingIsQuotedAndReadsBack(string name, string written, string readBack)
    {
        var text = Text(ManaBoxCsvWriter.Write([Row(name: name)]));
        var (_, mapped) = ReadBack(Row(name: name));

        Assert.StartsWith(Header + "\n" + written + ",STA,", text, StringComparison.Ordinal);
        Assert.Equal(readBack, mapped.Name);
    }

    [Theory]
    [InlineData("Lightning Bolt")]
    [InlineData("Jötun Grunt")]
    [InlineData("=1+1")]
    [InlineData("+Plus")]
    public void AnythingElseIsWrittenAsIs(string name)
    {
        var text = Text(ManaBoxCsvWriter.Write([Row(name: name)]));
        var (_, mapped) = ReadBack(Row(name: name));

        Assert.StartsWith(Header + "\n" + name + ",STA,", text, StringComparison.Ordinal);
        Assert.Equal(name, mapped.Name);
    }

    /// <summary>UTF-8 with no byte-order mark, and every line, the last included, ends with a line feed alone.</summary>
    [Fact]
    public void TheFileIsUtf8WithNoByteOrderMarkAndLineFeeds()
    {
        var bytes = ManaBoxCsvWriter.Write([Row(name: "Jötun Grunt"), Row(name: "Æther Vial")]);

        Assert.False(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]));
        Assert.Equal(new UTF8Encoding(false, true).GetString(bytes), Encoding.UTF8.GetString(bytes));
        Assert.True(bytes.AsSpan().IndexOf("\nJötun Grunt,"u8) >= 0);
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.Equal(3, bytes.Count(static b => b == (byte)'\n'));
    }

    /// <summary>The streaming writer gives the same bytes as the whole-file writer.</summary>
    [Fact]
    public void TheStreamingWriterWritesTheSameBytes()
    {
        var output = new ArrayBufferWriter<byte>();
        ManaBoxCsvWriter.WriteHeader(output);
        ManaBoxCsvWriter.WriteRow(output, Row());
        ManaBoxCsvWriter.WriteRow(output, Row(name: "Counterspell"));

        Assert.Equal(ManaBoxCsvWriter.Write([Row(), Row(name: "Counterspell")]), output.WrittenSpan.ToArray());
    }

    private static string Text(byte[] bytes) => new UTF8Encoding(false, true).GetString(bytes);

    /// <summary>
    /// Writes one row and reads it back as the import does: the parser's newline normalization,
    /// CSV reader, header recognition, and field mapping. The fields are the record the parser
    /// read, from its normalized source text.
    /// </summary>
    private static (IReadOnlyList<string> Fields, ManaBoxMappedRow Mapped) ReadBack(ManaBoxCsvRow row)
    {
        var parse = CollectionImportParser.Parse(ManaBoxCsvWriter.Write([row]));
        Assert.Null(parse.FileProblem);
        var mapped = Assert.Single(parse.Rows);
        var reader = new CollectionCsvReader(parse.SourceText!);
        Assert.True(reader.TryRead(out var headerRecord));
        Assert.IsType<ManaBoxHeaderRecognition.Supported>(ManaBoxHeader.Recognize(headerRecord.Fields));
        Assert.True(reader.TryRead(out var record));
        Assert.False(reader.TryRead(out _));
        Assert.Equal(18, record.Fields.Count);
        return (record.Fields, mapped);
    }
}
