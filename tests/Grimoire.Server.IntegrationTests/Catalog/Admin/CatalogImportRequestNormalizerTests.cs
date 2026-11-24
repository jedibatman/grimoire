using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Admin;
using Microsoft.Extensions.Logging.Abstractions;

namespace Grimoire.Server.IntegrationTests.Catalog.Admin;

/// <summary>
/// The loose binding and validation every administrator seam shares: only <c>true</c> and
/// <c>1</c> (bare or quoted) are truthy, optional strings are trimmed and absent when blank,
/// and the last duplicate member wins; then the source rules, path confinement, and
/// newest-first field messages.
/// </summary>
public sealed class CatalogImportRequestNormalizerTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("\"true\"", true)]
    [InlineData("\"1\"", true)]
    [InlineData("1", true)]
    [InlineData("false", false)]
    [InlineData("\"yes\"", false)]
    [InlineData("\"TRUE\"", false)]
    [InlineData("1.0", false)]
    [InlineData("2", false)]
    [InlineData("0", false)]
    [InlineData("null", false)]
    [InlineData("[true]", false)]
    public void ForceIsTrueOnlyForTrueOrOne(string force, bool expected)
    {
        Assert.Equal(expected, Bind($$"""{"source": "snapshot", "force": {{force}}}""").Force);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"snapshot\"")]
    [InlineData("3")]
    public void AnythingButAnObjectBindsAsAnEmptyRequest(string body)
    {
        Assert.Equal(new CatalogImportInput(null, false, false, null, null), Bind(body));
    }

    [Fact]
    public void AnAbsentBodyBindsAsAnEmptyRequest()
    {
        Assert.Equal(
            new CatalogImportInput(null, false, false, null, null),
            CatalogImportInput.FromJson(null, "source", "from_file", "sets_from_file"));
    }

    [Fact]
    public void FilesAreTrimmedAndBlankOrNonStringFilesAreAbsent()
    {
        var input = Bind("""{"source": "snapshot", "from_file": "  /imports/cards.json\t", "sets_from_file": "   "}""");
        Assert.Equal("/imports/cards.json", input.FromFile);
        Assert.Null(input.SetsFromFile);

        foreach (var value in new[] { "7", "true", "null", "{}", "[\"/imports/sets.json\"]" })
        {
            Assert.Null(Bind($$"""{"source": "snapshot", "sets_from_file": {{value}}}""").SetsFromFile);
        }
    }

    [Fact]
    public void TheLastDuplicateMemberWinsAndMemberNamesFollowTheTransport()
    {
        var input = Bind("""{"source": "seed", "source": "snapshot", "force": true, "force": "no"}""");
        Assert.Equal(("snapshot", false), (input.Source, input.Force));

        using var browser = JsonDocument.Parse("""{"source": "snapshot", "fromFile": "/a.json", "from_file": "/b.json"}""");
        Assert.Equal("/a.json", CatalogImportInput.FromJson(browser.RootElement, "source", "fromFile", "setsFromFile").FromFile);
    }

    [Theory]
    [InlineData("""{"source": " Snapshot "}""", "snapshot")]
    [InlineData("""{"source": "SEED"}""", "seed")]
    public void TheSourceIsTrimmedAndLowercased(string body, string expected)
    {
        var validation = Validate(Bind(body), importDirectory: null);
        Assert.True(validation.IsValid);
        Assert.Equal(expected, validation.Args!.SourceKind);
    }

    [Theory]
    [InlineData("{}", CatalogImportRequestNormalizer.BlankMessage)]
    [InlineData("""{"source": null}""", CatalogImportRequestNormalizer.BlankMessage)]
    [InlineData("""{"source": " "}""", CatalogImportRequestNormalizer.BlankMessage)]
    [InlineData("""{"source": "full"}""", CatalogImportRequestNormalizer.InvalidMessage)]
    [InlineData("""{"source": 1}""", CatalogImportRequestNormalizer.InvalidMessage)]
    [InlineData("""{"source": ["seed"]}""", CatalogImportRequestNormalizer.InvalidMessage)]
    public void AMissingOrUnsupportedSourceFailsUnderSourceKind(string body, string message)
    {
        var validation = Validate(Bind(body), importDirectory: null);

        Assert.False(validation.IsValid);
        Assert.Equal([CatalogImportRequestNormalizer.SourceKindField], validation.Errors.Keys);
        Assert.Equal([message], validation.Errors[CatalogImportRequestNormalizer.SourceKindField]);
    }

    [Fact]
    public void FilesAreConfinedAndAcceptedOnlyForSnapshots()
    {
        var directory = Directory.CreateTempSubdirectory("grimoire-normalizer-").FullName;
        try
        {
            var cards = Path.Combine(directory, "cards.json");
            File.WriteAllText(cards, "[]");

            var accepted = Validate(new CatalogImportInput("snapshot", false, true, cards, null), directory);
            Assert.True(accepted.IsValid);
            Assert.True(accepted.Args!.Force);
            Assert.EndsWith("/cards.json", accepted.Args.FromFile, StringComparison.Ordinal);
            Assert.Null(accepted.Args.SetsFromFile);

            var unconfigured = Validate(new CatalogImportInput("snapshot", false, false, cards, null), importDirectory: null);
            Assert.Equal(["server-local import files are not enabled"], unconfigured.Errors[CatalogImportRequestNormalizer.FromFileField]);

            // Field errors list the newest message first.
            var seed = Validate(new CatalogImportInput("seed", false, false, "relative.json", cards), directory);
            Assert.Equal(
                [CatalogImportRequestNormalizer.SnapshotOnlyMessage, "must be an absolute path"],
                seed.Errors[CatalogImportRequestNormalizer.FromFileField]);
            Assert.Equal(
                [CatalogImportRequestNormalizer.SnapshotOnlyMessage],
                seed.Errors[CatalogImportRequestNormalizer.SetsFromFileField]);

            // A command passes its values raw, so a blank one is refused rather than dropped.
            var blank = Validate(new CatalogImportInput("snapshot", false, false, "  ", null), directory);
            Assert.Equal([CatalogImportRequestNormalizer.BlankMessage], blank.Errors[CatalogImportRequestNormalizer.FromFileField]);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static CatalogImportInput Bind(string body)
    {
        using var document = JsonDocument.Parse(body);
        return CatalogImportInput.FromJson(document.RootElement, "source", "from_file", "sets_from_file");
    }

    private static CatalogImportValidation Validate(CatalogImportInput input, string? importDirectory) =>
        CatalogImportRequestNormalizer.Validate(input, importDirectory, NullLogger.Instance);
}
