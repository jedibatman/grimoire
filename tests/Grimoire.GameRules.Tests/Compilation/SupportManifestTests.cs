using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation.Verified;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The committed support manifests, the seed's, the walk fixture's, and the browser playtest
/// fixture's, pin their sources and the current compiler, and regenerate byte for byte (design
/// Decisions 8 and 18). One regeneration of each per test run serves all the checks. To accept an
/// intended change, run <see cref="SupportManifestBuilder.RegenerateCommand"/>, which writes all
/// three, review the printed summaries and diffs, and commit the manifests.
/// </summary>
public sealed class SupportManifestTests(ITestOutputHelper output)
{
    private static readonly Lazy<Regenerated> SeedRegeneration =
        new(static () => Regenerate(SupportManifestBuilder.FromCommittedSeed, SupportManifestBuilder.SeedManifestPath));

    private static readonly Lazy<Regenerated> FixtureRegeneration =
        new(static () => Regenerate(SupportManifestBuilder.FromWalkFixture, SupportManifestBuilder.FixtureManifestPath));

    private static readonly Lazy<Regenerated> BrowserFixtureRegeneration =
        new(static () => Regenerate(SupportManifestBuilder.FromBrowserFixture, SupportManifestBuilder.BrowserFixtureManifestPath));

    private static ParsedManifest CommittedSeed => SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.SeedManifestPath));

    private static ParsedManifest CommittedFixture => SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.FixtureManifestPath));

    private static ParsedManifest CommittedBrowserFixture => SupportManifestBuilder.Parse(File.ReadAllText(SupportManifestBuilder.BrowserFixtureManifestPath));

    [Fact]
    public void ManifestsPinTheirSources()
    {
        _ = SeedRegeneration.Value;
        _ = FixtureRegeneration.Value;
        _ = BrowserFixtureRegeneration.Value;

        Assert.Null(SupportManifestBuilder.SourceMismatch(CommittedSeed.Header, SupportManifestBuilder.SeedSource));
        Assert.Null(SupportManifestBuilder.SourceMismatch(CommittedFixture.Header, SupportManifestBuilder.FixtureSource));
        Assert.Null(SupportManifestBuilder.SourceMismatch(CommittedBrowserFixture.Header, SupportManifestBuilder.BrowserFixtureSource));
    }

    [Fact]
    public void ManifestsPinTheCurrentParserAndGrammar()
    {
        _ = SeedRegeneration.Value;
        _ = FixtureRegeneration.Value;
        _ = BrowserFixtureRegeneration.Value;

        Assert.Null(SupportManifestBuilder.VersionMismatch(CommittedSeed.Header, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest));
        Assert.Null(SupportManifestBuilder.VersionMismatch(CommittedFixture.Header, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest));
        Assert.Null(SupportManifestBuilder.VersionMismatch(CommittedBrowserFixture.Header, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest));
    }

    [Fact]
    public void SeedManifestRegeneratesByteIdentically() => AssertRegeneratesByteIdentically(SeedRegeneration.Value, SupportManifestBuilder.SeedManifestPath);

    [Fact]
    public void FixtureManifestRegeneratesByteIdentically() => AssertRegeneratesByteIdentically(FixtureRegeneration.Value, SupportManifestBuilder.FixtureManifestPath);

    [Fact]
    public void BrowserFixtureManifestRegeneratesByteIdentically() =>
        AssertRegeneratesByteIdentically(BrowserFixtureRegeneration.Value, SupportManifestBuilder.BrowserFixtureManifestPath);

    /// <summary>
    /// The browser fixture manifest holds the catalog fixture's served cards, the deck supplement's,
    /// and the playtest supplement's synthetic legendary Grizzly Bears, which a ready Commander deck
    /// needs granted; its directory holds nothing else.
    /// </summary>
    [Fact]
    public void TheBrowserFixtureManifestGrantsThePlaytestCommanderAndHoldsEveryServedCard()
    {
        var generation = BrowserFixtureRegeneration.Value.Generation;

        Assert.Equal(110, generation.Cards.Length);
        Assert.Equal(generation.Cards.Length, generation.Cards.Select(static card => card.Facts.OracleCardId).Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(generation.Cards, static card => card.Facts.OracleCardId == "50000000-0000-0000-0000-000000000001");
        var bears = Assert.Single(generation.Cards, static card => card.Facts.OracleCardId == "e0000000-0000-4000-8000-000000000001");
        Assert.Contains(bears.Tier.Tier, (string[])[SupportTiers.Covered, SupportTiers.Verified]);
        Assert.Contains(bears.Compiled.Rules, static rule => rule.Rule == OracleGrammar.LegendaryPermanent);
        Assert.Equal(
            ["rules_support_manifest.jsonl"],
            Directory.EnumerateFileSystemEntries(BrowserFixtureFacts.FixtureDirectory).Select(Path.GetFileName));
        Assert.Contains(SupportManifestSource.Fixture, CommittedBrowserFixture.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void TheBrowserFixtureReaderTakesOnlyOracleCardValuesAndUndoesDoubledQuotes()
    {
        var rows = BrowserFixtureFacts.OracleCardRows(
            """
            INSERT INTO public.catalog_prints (id, payload) VALUES ('p', '{}');
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, payload)
            VALUES
            ('a', 'mtg', 'scryfall', 'It''s', ARRAY['x', 'y']::character varying(255)[], '{"name": "It''s (one)"}'::jsonb),
            ('b', 'other', 'other', 'B', '{}'::character varying(255)[], '{}');
            INSERT INTO public.catalog_oracle_cards (id, game) SELECT id, game FROM pg_temp.elsewhere;
            """);

        Assert.Equal(
            [new BrowserFixtureFacts.OracleCardRow("a", "mtg", "scryfall", "{\"name\": \"It's (one)\"}"), new BrowserFixtureFacts.OracleCardRow("b", "other", "other", "{}")],
            rows);
    }

    [Fact]
    public void EveryFixtureCardIsVerified()
    {
        var generation = FixtureRegeneration.Value.Generation;

        Assert.Equal(48, generation.Cards.Length);
        Assert.All(generation.Cards, static card => Assert.Equal((card.Facts.Name, SupportTiers.Verified), (card.Facts.Name, card.Tier.Tier)));
        Assert.Equal(48, CommittedFixture.Rows.Count(static row => row.Tier == SupportTiers.Verified));
        Assert.Equal(CommittedFixture.Rows.Length, CommittedFixture.Rows.Count(static row => row.Tier == SupportTiers.Verified));
    }

    [Fact]
    public void EverySeedRowOfAWalkCardIsVerifiedAndNoOtherIs()
    {
        // Verified cases match by card name, so a walk card's seed rows carry its tier too; a seed
        // refresh that broke a pin would otherwise only move the row to covered with a pin mismatch.
        var walkNames = CommittedFixture.Rows.Select(static row => row.Name).ToHashSet(StringComparer.Ordinal);
        var seedWalkRows = CommittedSeed.Rows.Where(row => walkNames.Contains(row.Name)).ToArray();

        Assert.Equal(33, seedWalkRows.Select(static row => row.OracleId).Distinct(StringComparer.Ordinal).Count());
        Assert.All(seedWalkRows, static row => Assert.Equal((row.Name, SupportTiers.Verified), (row.Name, row.Tier)));
        Assert.All(CommittedSeed.Rows.Where(row => !walkNames.Contains(row.Name)), static row => Assert.NotEqual(SupportTiers.Verified, row.Tier));
    }

    [Fact]
    public void ASyntheticSeedGivesOneOrderedRowPerFaceUnderAHeader()
    {
        var manifest = Synthetic(SyntheticCards).Manifest;

        Assert.Equal(new ManifestHeader(SupportManifestBuilder.Format, OracleGrammar.ParserVersion, OracleGrammar.Starter.Digest, SeedSource, 3, 4), manifest.Header);
        Assert.Equal("rules-support-manifest-v2", manifest.Header.Format);
        Assert.Equal(
            ["00000000-0000-0000-0000-000000000001/0", "00000000-0000-0000-0000-000000000002/0", "00000000-0000-0000-0000-000000000002/1", "00000000-0000-0000-0000-000000000003/0"],
            manifest.Rows.Select(static row => row.OracleId + "/" + row.Face.ToString(CultureInfo.InvariantCulture)));
        Assert.Equal(
            [("complete", SupportTiers.Covered, true), ("failed", SupportTiers.NotSupported, false), ("partial", SupportTiers.NotSupported, false)],
            manifest.Rows.DistinctBy(static row => row.OracleId).Select(static row => (row.Outcome, row.Tier, row.RecordsDigest is not null)));
        Assert.Equal(OracleCompiler.Compile(SyntheticCards[1]).RecordsDigest, manifest.Rows[0].RecordsDigest);
        Assert.Null(manifest.Rows[1].TreeDigest);
        Assert.Contains("\"counts\":{\"outcome\":{\"complete\":1,\"failed\":1,\"partial\":1},\"tier\":{\"covered\":1,\"not_supported\":2,\"verified\":0}}", manifest.Lines[0], StringComparison.Ordinal);
        Assert.Contains("\"source\":{\"cardsSha256\":\"" + CardsSha + "\",\"kind\":\"seed\",\"manifestSha256\":\"" + ManifestSha + "\"}", manifest.Lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("comparison", string.Concat(manifest.Lines), StringComparison.Ordinal);
        Assert.Contains("\"recordsDigest\":null", manifest.Rows[3].Line, StringComparison.Ordinal);
        Assert.Contains("\"reasons\":[{\"code\":\"unsupported_layout\"}]", manifest.Rows[2].Line, StringComparison.Ordinal);
        Assert.Contains("\"code\":\"characteristic_not_modeled\",\"detail\":\"card_shape\"", manifest.Rows[3].Line, StringComparison.Ordinal);
        Assert.Contains("{\"code\":\"unmapped_span\",\"end\":", manifest.Rows[3].Line, StringComparison.Ordinal);
        Assert.EndsWith("\n", System.Text.Encoding.UTF8.GetString(manifest.Bytes), StringComparison.Ordinal);
        Assert.Equal(manifest.Bytes, SupportManifestBuilder.Parse(System.Text.Encoding.UTF8.GetString(manifest.Bytes)).Bytes);
        Assert.Null(SupportManifestBuilder.Differences(manifest, Synthetic(SyntheticCards).Manifest));
    }

    [Fact]
    public void AFixtureSourceHoldsOnlyItsCardFileDigest()
    {
        var manifest = SupportManifestBuilder.Build(SyntheticCards, FixtureSource, [], NoCases).Manifest;

        Assert.Equal(FixtureSource, manifest.Header.Source);
        Assert.Contains("\"source\":{\"cardsSha256\":\"" + CardsSha + "\",\"kind\":\"fixture\"}", manifest.Lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public void AVerifiedCaseMakesACoveredCardVerifiedAndAPinMismatchKeepsItCoveredWithItsReason()
    {
        var bear = OracleCompiler.Compile(SyntheticCards[1]);
        var passing = new VerifiedCase(
            "Test Bear",
            [.. bear.Faces.Select(static face => face.TextDigest)],
            [.. bear.Faces.Select(static face => face.TreeDigest)],
            bear.RecordsDigest!,
            static () => { });

        var verified = SupportManifestBuilder.Build(SyntheticCards, SeedSource, [], Cases(passing)).Manifest;
        var mismatched = SupportManifestBuilder.Build(SyntheticCards, SeedSource, [], Cases(passing with { RecordsDigest = new string('0', 64) })).Manifest;
        var failing = SupportManifestBuilder.Build(SyntheticCards, SeedSource, [], Cases(passing with { Run = static () => Assert.Fail("probe") })).Manifest;

        Assert.Equal(SupportTiers.Verified, verified.Rows[0].Tier);
        Assert.Contains("\"tier\":{\"covered\":0,\"not_supported\":2,\"verified\":1}", verified.Lines[0], StringComparison.Ordinal);
        Assert.Equal(SupportTiers.Covered, mismatched.Rows[0].Tier);
        Assert.Contains("\"tierReasons\":[{\"code\":\"" + SupportTierReasons.VerifiedPinMismatch + "\"}]", mismatched.Rows[0].Line, StringComparison.Ordinal);
        Assert.Equal(SupportTiers.Covered, failing.Rows[0].Tier);
        Assert.Contains("\"tierReasons\":[]", failing.Rows[0].Line, StringComparison.Ordinal);

        // Covered and verified are both supported tiers, so moving between them is neither a gain nor a loss.
        var differences = SupportManifestBuilder.Differences(Synthetic(SyntheticCards).Manifest, verified);
        Assert.NotNull(differences);
        Assert.DoesNotContain("tier gained", differences, StringComparison.Ordinal);
        Assert.Contains("other change: 1\n", differences, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUntestedTemplateIsNamedInTheRowsTierReasons()
    {
        var manifest = SupportManifestBuilder.Build(SyntheticCards, SeedSource, [OracleGrammar.CreatureStats], NoCases).Manifest;

        Assert.Equal(SupportTiers.NotSupported, manifest.Rows[0].Tier);
        Assert.Contains("\"tierReasons\":[{\"code\":\"template_untested\",\"detail\":\"characteristic.creature-stats\"}]", manifest.Rows[0].Line, StringComparison.Ordinal);
    }

    [Fact]
    public void ADifferentSourceFailsWithTheSourceMismatchMessage()
    {
        var header = Synthetic(SyntheticCards).Manifest.Header;

        Assert.Null(SupportManifestBuilder.SourceMismatch(header, SeedSource));
        Assert.StartsWith("Source mismatch: ", SupportManifestBuilder.SourceMismatch(header, SeedSource with { CardsSha256 = new string('c', 64) }), StringComparison.Ordinal);
        Assert.StartsWith("Source mismatch: ", SupportManifestBuilder.SourceMismatch(header, SeedSource with { ManifestSha256 = new string('c', 64) }), StringComparison.Ordinal);
        Assert.StartsWith("Source mismatch: ", SupportManifestBuilder.SourceMismatch(header, FixtureSource), StringComparison.Ordinal);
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

    private static SupportManifestSource SeedSource { get; } = new() { Kind = SupportManifestSource.Seed, CardsSha256 = CardsSha, ManifestSha256 = ManifestSha };

    private static SupportManifestSource FixtureSource { get; } = new() { Kind = SupportManifestSource.Fixture, CardsSha256 = CardsSha };

    private static IReadOnlyDictionary<string, VerifiedCase> NoCases { get; } = new Dictionary<string, VerifiedCase>(StringComparer.Ordinal);

    private static Dictionary<string, VerifiedCase> Cases(VerifiedCase verified) => new(StringComparer.Ordinal) { [verified.Name] = verified };

    /// <summary>A Complete creature, a split card that fails per face, and a Partial instant, out of Oracle ID order.</summary>
    private static ImmutableArray<CatalogCardFacts> SyntheticCards { get; } =
    [
        new CatalogCardFacts
        {
            OracleCardId = "00000000-0000-0000-0000-000000000003",
            Name = "Test Ritual",
            Layout = "normal",
            PayloadTypeLine = "Sorcery",
            PayloadManaCost = "{R}",
            OracleText = "Add {R}{R}{R}.",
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

    private static SupportManifestBuilder.Generation Synthetic(ImmutableArray<CatalogCardFacts> cards) => SupportManifestBuilder.Build(cards, SeedSource, [], NoCases);

    private void AssertRegeneratesByteIdentically(Regenerated regenerated, string path)
    {
        output.WriteLine("regenerated in " + regenerated.Elapsed.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture) + " s");
        if (regenerated.Written is not null)
        {
            output.WriteLine(regenerated.Written);
        }

        output.WriteLine(SupportManifestBuilder.Summary(regenerated.Generation));
        var differences = SupportManifestBuilder.FileDifferences(File.ReadAllBytes(path), regenerated.Generation.Manifest);
        Assert.True(differences is null, differences);
    }

    /// <summary>A regeneration, how long it took, and, in write mode, what writing it changed.</summary>
    private sealed record Regenerated(SupportManifestBuilder.Generation Generation, TimeSpan Elapsed, string? Written);

    /// <summary>Regenerates once per run and, in write mode, applies the writer guard and writes the file.</summary>
    private static Regenerated Regenerate(Func<SupportManifestBuilder.Generation> build, string path)
    {
        var clock = Stopwatch.StartNew();
        var generation = build();
        clock.Stop();
        if (Environment.GetEnvironmentVariable(SupportManifestBuilder.WriteVariable) != "1")
        {
            return new Regenerated(generation, clock.Elapsed, null);
        }

        return new Regenerated(generation, clock.Elapsed, SupportManifestBuilder.Write(path, generation.Manifest));
    }
}
