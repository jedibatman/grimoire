using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Parsing;

namespace Grimoire.Server.IntegrationTests.Decks;

/// <summary>
/// Parses every file under <c>tests/Fixtures/decks/import-corpus</c> and compares each result
/// (rows, issues, ignored lines, touched sections, validity, and source hash) with the
/// committed expectation <c>tests/Fixtures/decks/import-corpus.expected.json</c>.
/// <para>
/// The expectation changes only with a reviewed parser or corpus change. To regenerate it,
/// run this class with <c>GRIMOIRE_DECK_CORPUS_WRITE=1</c>, review the diff of the
/// expectation file, and commit it with the change:
/// <code>
/// GRIMOIRE_DECK_CORPUS_WRITE=1 dotnet test --project tests/Grimoire.Server.IntegrationTests -c Release --filter-class Grimoire.Server.IntegrationTests.Decks.DeckImportCorpusTests
/// </code>
/// </para>
/// </summary>
public sealed class DeckImportCorpusTests
{
    public const string WriteVariable = "GRIMOIRE_DECK_CORPUS_WRITE";

    private static readonly string ExpectationPath =
        Path.Combine(DeckImportCorpus.RepositoryRoot, "tests", "Fixtures", "decks", "import-corpus.expected.json");

    [Fact]
    public void EveryCorpusFileParsesAsExpected()
    {
        Assert.NotEmpty(DeckImportCorpus.Files);

        var rendered = Render();
        Assert.Equal(rendered, Render());

        if (Environment.GetEnvironmentVariable(WriteVariable) == "1")
        {
            File.WriteAllText(ExpectationPath, rendered, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        Assert.True(
            File.Exists(ExpectationPath),
            $"{ExpectationPath} is missing; run this class with {WriteVariable}=1 to create it.");
        var expectedText = File.ReadAllText(ExpectationPath, Encoding.UTF8).ReplaceLineEndings("\n");

        var expected = ResultsByFile(expectedText);
        var actual = ResultsByFile(rendered);
        var differing = expected.Keys.Union(actual.Keys, StringComparer.Ordinal)
            .Where(file => !expected.TryGetValue(file, out var left) ||
                           !actual.TryGetValue(file, out var right) ||
                           !JsonNode.DeepEquals(left, right))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(
            differing.Count == 0,
            $"The parser's output differs from {ExpectationPath} for: {string.Join(", ", differing)}. " +
            $"If the change is intended, regenerate the file with {WriteVariable}=1 and review its diff.");
        Assert.Equal(expectedText, rendered);
    }

    [Fact]
    public void EveryCorpusParseHoldsTheResultInvariants()
    {
        foreach (var file in DeckImportCorpus.Files)
        {
            var result = DeckImportTextParser.Parse(DeckImportCorpus.Read(file));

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
    }

    private static Dictionary<string, JsonNode?> ResultsByFile(string document) =>
        JsonNode.Parse(document)!["files"]!.AsArray()
            .ToDictionary(static entry => entry!["file"]!.GetValue<string>(), static entry => entry!["result"], StringComparer.Ordinal);

    /// <summary>
    /// The expectation document: every corpus file in ordinal path order, each result's keys
    /// in ordinal order, touched sections sorted, and quantities as decimal strings.
    /// </summary>
    private static string Render()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("files");
            foreach (var file in DeckImportCorpus.Files)
            {
                writer.WriteStartObject();
                writer.WriteString("file", file);
                writer.WritePropertyName("result");
                WriteResult(writer, DeckImportTextParser.Parse(DeckImportCorpus.Read(file)));
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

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
            if (issue.LineNumber is { } lineNumber)
            {
                writer.WriteNumber("lineNumber", lineNumber);
            }
            else
            {
                writer.WriteNull("lineNumber");
            }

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

    private static string SectionToken(DeckSection section) => section switch
    {
        DeckSection.Mainboard => "mainboard",
        DeckSection.Sideboard => "sideboard",
        DeckSection.Maybeboard => "maybeboard",
        DeckSection.Commander => "commander",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, null)
    };
}
