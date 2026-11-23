using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;

namespace Grimoire.Server.IntegrationTests.Decks;

/// <summary>
/// The target side of parser parity (migrate-decks-and-import design Decision 15). It parses
/// every corpus file with <see cref="DeckImportTextParser"/> and renders the same JSON shape as
/// <c>scripts/target/deck-parity/reference.exs</c>. With <c>GRIMOIRE_DECK_PARITY_OUT</c> set to
/// a path (relative paths resolve against the repository root), it also writes that document
/// for <c>scripts/target/deck-parity/compare.mjs</c>:
/// <code>
/// GRIMOIRE_DECK_PARITY_OUT=.tmp/deck-parity/target.json dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --no-build --filter-class '*DeckImportParityRunnerTests'
/// </code>
/// Without the variable it still parses the whole corpus and checks the result invariants.
/// </summary>
public sealed class DeckImportParityRunnerTests
{
    public const string OutputVariable = "GRIMOIRE_DECK_PARITY_OUT";

    [Fact]
    public void ParsesTheWholeCorpusIntoTheReferenceShape()
    {
        Assert.NotEmpty(DeckImportCorpus.Files);

        var first = Render();
        Assert.Equal(first, Render());

        var output = Environment.GetEnvironmentVariable(OutputVariable);
        if (!string.IsNullOrWhiteSpace(output))
        {
            var path = Path.GetFullPath(output, DeckImportCorpus.RepositoryRoot);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, first);
        }
    }

    private static byte[] Render()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("files");
            foreach (var file in DeckImportCorpus.Files)
            {
                var result = DeckImportTextParser.Parse(DeckImportCorpus.Read(file));
                CheckInvariants(file, result);

                writer.WriteStartObject();
                writer.WriteString("file", file);
                writer.WritePropertyName("result");
                WriteResult(writer, result);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
        return stream.ToArray();
    }

    /// <summary>Holds for every parse: the hash covers the source text, and validity follows the issues.</summary>
    private static void CheckInvariants(string file, DeckImportParseResult result)
    {
        if (result.SourceText is not null)
        {
            Assert.True(
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result.SourceText))) == result.SourceHash,
                $"{file}: the source hash does not cover the source text");
        }

        Assert.True(
            result.IsValid == (result.Rows.Count > 0 && result.Issues.All(static issue => issue.Severity != DeckImportIssueSeverity.Error)),
            $"{file}: validity does not follow the rows and issues");
        Assert.True(
            result.TouchedSections.SetEquals(result.Rows.Select(static row => row.Section)),
            $"{file}: touched sections do not follow the rows");
    }

    // Keys are written in ordinal order, as Jason encodes the reference's small string-keyed maps.
    private static void WriteResult(Utf8JsonWriter writer, DeckImportParseResult result)
    {
        writer.WriteStartObject();
        writer.WriteStartArray("ignoredLines");
        foreach (var ignored in result.IgnoredLines)
        {
            writer.WriteStartObject();
            writer.WriteNumber("lineNumber", ignored.LineNumber);
            writer.WriteString("rawLine", ignored.RawLine);
            writer.WriteString("reason", ignored.Reason);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("issues");
        foreach (var issue in result.Issues)
        {
            writer.WriteStartObject();
            writer.WriteString("code", issue.Code);
            writer.WriteStartObject("details");
            foreach (var (key, value) in issue.Details.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WriteString(key, value);
            }

            writer.WriteEndObject();
            WriteNullableNumber(writer, "lineNumber", issue.LineNumber);
            writer.WriteString("message", issue.Message);
            writer.WriteString("rawLine", issue.RawLine);
            writer.WriteString("severity", issue.Severity == DeckImportIssueSeverity.Error ? "error" : "warning");
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteStartArray("rows");
        foreach (var row in result.Rows)
        {
            writer.WriteStartObject();
            writer.WriteString("collectorNumber", row.CollectorNumber);
            writer.WriteNumber("lineNumber", row.LineNumber);
            writer.WriteString("name", row.Name);
            writer.WriteString("quantity", row.Quantity.ToString(CultureInfo.InvariantCulture));
            writer.WriteString("rawLine", row.RawLine);
            writer.WriteString("role", row.Role);
            writer.WriteString("section", SectionToken(row.Section));
            writer.WriteString("setCode", row.SetCode);
            writer.WriteStartArray("warnings");
            foreach (var warning in row.Warnings)
            {
                writer.WriteStringValue(warning);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteString("sourceHash", result.SourceHash);
        writer.WriteStartArray("touchedSections");
        foreach (var section in result.TouchedSections.Select(SectionToken).Order(StringComparer.Ordinal))
        {
            writer.WriteStringValue(section);
        }

        writer.WriteEndArray();
        writer.WriteBoolean("valid", result.IsValid);
        writer.WriteEndObject();
    }

    private static void WriteNullableNumber(Utf8JsonWriter writer, string name, int? value)
    {
        if (value is { } number)
        {
            writer.WriteNumber(name, number);
        }
        else
        {
            writer.WriteNull(name);
        }
    }

    private static string SectionToken(DeckSection section) => section switch
    {
        DeckSection.Mainboard => "mainboard",
        DeckSection.Sideboard => "sideboard",
        DeckSection.Maybeboard => "maybeboard",
        DeckSection.Commander => "commander",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };
}
