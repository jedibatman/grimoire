using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The committed support manifest pins the committed seed and the current compiler, and regenerates
/// byte for byte (design Decision 12). One regeneration per test run serves all three checks. To
/// accept an intended change, run <see cref="SupportManifestBuilder.RegenerateCommand"/>, review the printed
/// summary and the diff, and commit the manifest.
/// </summary>
public sealed class SupportManifestTests(ITestOutputHelper output)
{
    private static readonly Lazy<(SupportManifestBuilder.Generation Generation, TimeSpan Elapsed, string? Written)> Regeneration = new(Regenerate);

    private static ParsedManifest Committed => SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.ManifestPath));

    [Fact]
    public void ManifestPinsTheCommittedSeed()
    {
        _ = Regeneration.Value;

        Assert.Null(SupportManifestBuilder.SeedMismatch(
            Committed.Header,
            SupportManifestBuilder.FileSha256(CatalogSeedReader.CardsPath),
            SupportManifestBuilder.FileSha256(CatalogSeedReader.ManifestPath)));
    }

    [Fact]
    public void ManifestPinsTheCurrentParserAndGrammar()
    {
        _ = Regeneration.Value;

        Assert.Null(SupportManifestBuilder.VersionMismatch(Committed.Header, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest));
    }

    [Fact]
    public void ManifestRegeneratesByteIdentically()
    {
        var (generation, elapsed, written) = Regeneration.Value;
        output.WriteLine("regenerated in " + elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        if (written is not null)
        {
            output.WriteLine(written);
        }

        output.WriteLine(SupportManifestBuilder.Summary(generation));
        var differences = SupportManifestBuilder.FileDifferences(File.ReadAllBytes(SupportManifestBuilder.ManifestPath), generation.Manifest);
        Assert.True(differences is null, differences);
    }

    [Fact]
    public void ASyntheticSeedGivesOneOrderedRowPerFaceUnderAHeader()
    {
        var manifest = Synthetic(SyntheticCards).Manifest;

        Assert.Equal(new ManifestHeader(SupportManifestBuilder.Format, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest, CardsSha, ManifestSha, 3, 4), manifest.Header);
        Assert.Equal(
            ["00000000-0000-0000-0000-000000000001/0", "00000000-0000-0000-0000-000000000002/0", "00000000-0000-0000-0000-000000000002/1", "00000000-0000-0000-0000-000000000003/0"],
            manifest.Rows.Select(static row => row.OracleId + "/" + row.Face.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal(
            [("complete", SupportTiers.Covered, ProviderComparison.Same), ("failed", SupportTiers.NotSupported, ProviderComparison.Neither), ("partial", SupportTiers.NotSupported, ProviderComparison.Neither)],
            manifest.Rows.DistinctBy(static row => row.OracleId).Select(static row => (row.Outcome, row.Tier, row.Comparison)));
        Assert.Null(manifest.Rows[1].TreeDigest);
        Assert.Contains("\"counts\":{\"comparison\":{\"compiler_only\":0,\"neither\":2,\"provider_only\":0,\"records_differ\":0,\"same\":1}", manifest.Lines[0], StringComparison.Ordinal);
        Assert.Contains("\"reasons\":[{\"code\":\"unsupported_layout\"}]", manifest.Rows[2].Line, StringComparison.Ordinal);
        Assert.Contains("\"code\":\"characteristic_not_modeled\",\"detail\":\"card_shape\"", manifest.Rows[3].Line, StringComparison.Ordinal);
        Assert.Contains("{\"code\":\"unmapped_span\",\"end\":", manifest.Rows[3].Line, StringComparison.Ordinal);
        Assert.EndsWith("\n", System.Text.Encoding.UTF8.GetString(manifest.Bytes), StringComparison.Ordinal);
        Assert.Equal(manifest.Bytes, SupportManifestBuilder.Parse(System.Text.Encoding.UTF8.GetString(manifest.Bytes)).Bytes);
        Assert.Null(SupportManifestBuilder.Differences(manifest, Synthetic(SyntheticCards).Manifest));
    }

    [Fact]
    public void AnUntestedTemplateIsNamedInTheRowsTierReasons()
    {
        var manifest = SupportManifestBuilder.Build(SyntheticCards, CardsSha, ManifestSha, [OracleGrammar.CreatureStats]).Manifest;

        Assert.Equal(SupportTiers.NotSupported, manifest.Rows[0].Tier);
        Assert.Contains("\"tierReasons\":[{\"code\":\"template_untested\",\"detail\":\"characteristic.creature-stats\"}]", manifest.Rows[0].Line, StringComparison.Ordinal);
    }

    [Fact]
    public void ADifferentSeedFailsWithTheSeedMismatchMessage()
    {
        var header = Synthetic(SyntheticCards).Manifest.Header;

        Assert.Null(SupportManifestBuilder.SeedMismatch(header, CardsSha, ManifestSha));
        Assert.StartsWith("Seed mismatch: ", SupportManifestBuilder.SeedMismatch(header, new string('c', 64), ManifestSha), StringComparison.Ordinal);
        Assert.StartsWith("Seed mismatch: ", SupportManifestBuilder.SeedMismatch(header, CardsSha, new string('c', 64)), StringComparison.Ordinal);
    }

    [Fact]
    public void ADifferentParserOrGrammarFailsWithTheVersionMismatchMessage()
    {
        var header = Synthetic(SyntheticCards).Manifest.Header;

        Assert.Null(SupportManifestBuilder.VersionMismatch(header, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest));
        Assert.StartsWith("Version mismatch: ", SupportManifestBuilder.VersionMismatch(header, "oracle-parser-0", OracleGrammar.Starter.Digest), StringComparison.Ordinal);
        Assert.StartsWith("Version mismatch: ", SupportManifestBuilder.VersionMismatch(header, OracleGrammar.ParserVersion, new string('0', 64)), StringComparison.Ordinal);
    }

    [Fact]
    public void TheWriterGuardRefusesAChangedTreeForAnUnchangedInputUnderTheSameVersions()
    {
        var generated = Synthetic(SyntheticCards).Manifest;
        var committed = generated with { Rows = generated.Rows.SetItem(0, generated.Rows[0] with { TreeDigest = new string('f', 64) }) };
        var otherOutcome = generated with { Rows = generated.Rows.SetItem(3, generated.Rows[3] with { Outcome = "complete" }) };
        var otherGrammar = committed with { Header = committed.Header with { GrammarDigest = new string('0', 64) } };

        Assert.Equal(["00000000-0000-0000-0000-000000000001 face 0 (Test Bear) changed its outcome or tree with an unchanged input"], SupportManifestBuilder.GuardViolations(committed, generated));
        Assert.Single(SupportManifestBuilder.GuardViolations(otherOutcome, generated));
        Assert.Empty(SupportManifestBuilder.GuardViolations(otherGrammar, generated));
        Assert.Empty(SupportManifestBuilder.GuardViolations(generated, generated));
    }

    [Fact]
    public void ChangedKeywordsWithUnchangedTextRegenerateWithoutAGuardFailure()
    {
        var before = Synthetic(SyntheticCards).Manifest;
        var after = Synthetic(SyntheticCards.SetItem(1, SyntheticCards[1] with { Keywords = ["Flying"] })).Manifest;

        Assert.NotEqual(before.Rows[0].InputDigest, after.Rows[0].InputDigest);
        Assert.Equal(before.Rows[0].Line.Split("\"textDigest\":")[1][..66], after.Rows[0].Line.Split("\"textDigest\":")[1][..66]);
        Assert.Equal("partial", after.Rows[0].Outcome);
        Assert.Empty(SupportManifestBuilder.GuardViolations(before, after));
        var differences = SupportManifestBuilder.Differences(before, after);
        Assert.NotNull(differences);
        Assert.Contains("tier lost: 1\n  00000000-0000-0000-0000-000000000001 face 0 Test Bear\n", differences, StringComparison.Ordinal);
        Assert.Contains("outcome changed: 1\n", differences, StringComparison.Ordinal);
        Assert.Contains("header changed\n", differences, StringComparison.Ordinal);
    }

    [Fact]
    public void AddedAndRemovedRowsAreListed()
    {
        var before = Synthetic(SyntheticCards).Manifest;
        var after = Synthetic(SyntheticCards.RemoveAt(0)).Manifest;

        var differences = SupportManifestBuilder.Differences(before, after)!;
        Assert.Contains("removed: 1\n", differences, StringComparison.Ordinal);
        Assert.Contains("added: 1\n", SupportManifestBuilder.Differences(after, before)!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheByteCheckFailsOnAnyByteOutsideTheRows()
    {
        var manifest = Synthetic(SyntheticCards).Manifest;
        var bytes = manifest.Bytes;

        Assert.Null(SupportManifestBuilder.FileDifferences(bytes, manifest));
        Assert.StartsWith("The committed manifest's bytes differ", SupportManifestBuilder.FileDifferences(bytes[..^1], manifest), StringComparison.Ordinal);
        Assert.StartsWith("The committed manifest's bytes differ", SupportManifestBuilder.FileDifferences([.. bytes, (byte)'\n'], manifest), StringComparison.Ordinal);
        Assert.Contains("other change: 4\n", SupportManifestBuilder.FileDifferences(System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes).Replace("\n", "\r\n", StringComparison.Ordinal)), manifest), StringComparison.Ordinal);
        Assert.StartsWith("The committed manifest does not parse", SupportManifestBuilder.FileDifferences([.. bytes, .. "<<<<<<< HEAD\n"u8.ToArray()], manifest), StringComparison.Ordinal);
    }

    [Fact]
    public void TheWriterAppliesTheGuardAndLeavesARefusedFileUnchanged()
    {
        var generated = Synthetic(SyntheticCards).Manifest;
        var treeDigest = generated.Rows[0].TreeDigest!;
        var tampered = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(generated.Bytes).Replace(treeDigest, new string('f', 64), StringComparison.Ordinal));
        var directory = Directory.CreateTempSubdirectory("grimoire-support-manifest-");
        try
        {
            var path = Path.Combine(directory.FullName, "manifest.jsonl");
            File.WriteAllBytes(path, tampered);
            var refusal = Assert.Throws<InvalidOperationException>(() => SupportManifestBuilder.Write(path, generated));
            Assert.Contains("00000000-0000-0000-0000-000000000001 face 0 (Test Bear)", refusal.Message, StringComparison.Ordinal);
            Assert.Equal(tampered, File.ReadAllBytes(path));

            File.WriteAllBytes(path, generated.Bytes[..^1]);
            Assert.Contains("differ from the regeneration outside its lines", SupportManifestBuilder.Write(path, generated), StringComparison.Ordinal);
            Assert.Equal(generated.Bytes, File.ReadAllBytes(path));
            Assert.EndsWith("no changes", SupportManifestBuilder.Write(path, generated), StringComparison.Ordinal);

            File.WriteAllBytes(path, "<<<<<<< HEAD\n"u8.ToArray());
            Assert.Contains("check out or delete the file", Assert.Throws<InvalidOperationException>(() => SupportManifestBuilder.Write(path, generated)).Message, StringComparison.Ordinal);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private const string CardsSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ManifestSha = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    /// <summary>A Complete creature, a split card that fails per face, and a Partial instant, out of Oracle ID order.</summary>
    private static ImmutableArray<CatalogCardFacts> SyntheticCards { get; } =
    [
        new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-0000-0000-000000000003",
            Name = "Test Bolt",
            Layout = "normal",
            PayloadTypeLine = "Instant",
            PayloadManaCost = "{R}",
            OracleText = "Test Bolt deals 3 damage to any target.",
        },
        new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-0000-0000-000000000001",
            Name = "Test Bear",
            Layout = "normal",
            PayloadTypeLine = "Creature — Bear",
            PayloadManaCost = "{1}{G}",
            OracleText = "",
            Power = "2",
            Toughness = "2",
        },
        new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-0000-0000-000000000002",
            Name = "Fire // Ice",
            Layout = "split",
            PayloadTypeLine = "Instant // Instant",
            CardFaces = [new CatalogCardFace { Name = "Fire", TypeLine = "Instant", OracleText = "Scry 1." }, new CatalogCardFace { Name = "Ice", TypeLine = "Instant", OracleText = "Scry 2." }],
        },
    ];

    private static SupportManifestBuilder.Generation Synthetic(ImmutableArray<CatalogCardFacts> cards) => SupportManifestBuilder.Build(cards, CardsSha, ManifestSha, []);

    /// <summary>Regenerates once per run and, in write mode, applies the writer guard and writes the file.</summary>
    private static (SupportManifestBuilder.Generation, TimeSpan, string?) Regenerate()
    {
        var clock = Stopwatch.StartNew();
        var generation = SupportManifestBuilder.FromCommittedSeed();
        clock.Stop();
        if (Environment.GetEnvironmentVariable(SupportManifestBuilder.WriteVariable) != "1")
        {
            return (generation, clock.Elapsed, null);
        }

        return (generation, clock.Elapsed, SupportManifestBuilder.Write(SupportManifestBuilder.ManifestPath, generation.Manifest));
    }
}
