using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// The library's manifest model (design Decision 9): <see cref="SupportManifest.Parse"/> reads lines
/// without I/O and never throws, <see cref="SupportManifest.FromRows"/> and
/// <see cref="SupportManifestRows.FromCompilation"/> build test manifests, and
/// <see cref="SupportManifest.Assess"/> gives each assessment state.
/// </summary>
public sealed class SupportManifestModelTests
{
    [Fact]
    public void TheCommittedManifestsParseAsAvailable()
    {
        var seed = SupportManifest.Parse(File.ReadLines(SupportManifestBuilder.SeedManifestPath));
        var fixture = SupportManifest.Parse(File.ReadLines(SupportManifestBuilder.FixtureManifestPath));

        Assert.Equal(SupportManifestAvailability.Available, seed.Availability);
        Assert.Equal(SupportManifestSource.Seed, seed.Header!.Source!.Kind);
        Assert.Equal(seed.Header.Cards, seed.Manifest.Rows.Count);
        Assert.Equal(SupportManifest.Format, seed.Header.Format);
        Assert.Equal(OracleCompilation.ParserVersion, seed.Header.ParserVersion);
        Assert.Equal(OracleCompilation.GrammarDigest, seed.Header.GrammarDigest);
        Assert.Equal(SupportManifestAvailability.Available, fixture.Availability);
        Assert.Equal(SupportManifestSource.Fixture, fixture.Header!.Source!.Kind);
        Assert.Null(fixture.Header.Source.ManifestSha256);
        Assert.Equal(48, fixture.Manifest.Rows.Count);
        Assert.All(fixture.Manifest.Rows.Values, static row => Assert.Equal(SupportTiers.Verified, row.Tier));
    }

    [Fact]
    public void TheVersionsAreTheCompilersOwn()
    {
        Assert.Equal(OracleGrammar.ParserVersion, OracleCompilation.ParserVersion);
        Assert.Equal(OracleGrammar.Starter.Digest, OracleCompilation.GrammarDigest);
    }

    [Fact]
    public void ParsedRowsCarryTheBuildersCardAndFaceFields()
    {
        var lines = BuiltLines();
        var parse = SupportManifest.Parse(lines);

        Assert.Equal(SupportManifestAvailability.Available, parse.Availability);
        Assert.Same(parse.Header, parse.Manifest.Header);
        Assert.Equal(["00000000-0000-0000-0000-000000000001", "00000000-0000-0000-0000-000000000002"], parse.Manifest.Rows.Keys);
        var bear = parse.Manifest.Rows["00000000-0000-0000-0000-000000000001"];
        var split = parse.Manifest.Rows["00000000-0000-0000-0000-000000000002"];
        var expected = SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered);
        Assert.Equal((expected.Name, expected.InputDigest, expected.RecordsDigest, expected.Outcome, expected.Tier), (bear.Name, bear.InputDigest, bear.RecordsDigest, bear.Outcome, bear.Tier));
        Assert.Equal(expected.Faces, bear.Faces);
        Assert.Empty(bear.TierReasons);
        Assert.Equal([0, 1], split.Faces.Select(static face => face.Index));
        Assert.All(split.Faces, static face => Assert.Null(face.TreeDigest));
        Assert.Equal("failed", split.Outcome);
        Assert.Null(split.RecordsDigest);
        Assert.Equal([new SupportTierReason(SupportTierReasons.NotComplete, null)], split.TierReasons);
        Assert.Equal(new Dictionary<string, long> { ["complete"] = 1, ["failed"] = 1, ["partial"] = 0 }, parse.Header!.OutcomeCounts);
        Assert.Equal(new Dictionary<string, long> { ["covered"] = 1, ["not_supported"] = 1, ["verified"] = 0 }, parse.Header.TierCounts);
        Assert.Equal((2L, 3L), (parse.Header.Cards, parse.Header.Rows));
    }

    [Fact]
    public void MalformedLinesAndOtherFormatsAreMalformedWithoutThrowing()
    {
        var lines = BuiltLines();
        var header = lines[0];

        AssertMalformed([], expectHeader: false);
        AssertMalformed([""], expectHeader: false);
        AssertMalformed(["not json"], expectHeader: false);
        AssertMalformed([header.Replace(SupportManifest.Format, "rules-support-manifest-v1", StringComparison.Ordinal), .. lines[1..]], expectHeader: false);
        AssertMalformed([header.Replace("\"kind\":\"seed\"", "\"kind\":\"other\"", StringComparison.Ordinal), .. lines[1..]], expectHeader: false);
        AssertMalformed([header, lines[1], lines[2][..^5]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2], ""], expectHeader: true);
        AssertMalformed([header, lines[2], lines[1], lines[3]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[3], lines[2]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2], lines[2]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2]], expectHeader: true);
        AssertMalformed([header.Replace("\"cards\":2", "\"cards\":3", StringComparison.Ordinal), .. lines[1..]], expectHeader: true);
        AssertMalformed([header.Replace("\"complete\":1", "\"complete\":0", StringComparison.Ordinal), .. lines[1..]], expectHeader: true);
        AssertMalformed([header, lines[1].Replace("\"tier\":\"covered\"", "\"tier\":\"famous\"", StringComparison.Ordinal), lines[2], lines[3]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2].Replace("\"tier\":\"not_supported\"", "\"tier\":\"covered\"", StringComparison.Ordinal), lines[3]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2], lines[3].Replace("\"name\":\"Fire // Ice\"", "\"name\":\"Ice\"", StringComparison.Ordinal)], expectHeader: true);
        AssertMalformed([header, lines[1].Replace("\"inputDigest\":", "\"inputDigestX\":", StringComparison.Ordinal), lines[2], lines[3]], expectHeader: true);
        AssertMalformed([header, lines[1].Replace("\"face\":0", "\"face\":\"0\"", StringComparison.Ordinal), lines[2], lines[3]], expectHeader: true);
        AssertMalformed([header, lines[1], lines[2].Replace("not_complete", "not_a_reason", StringComparison.Ordinal), lines[3].Replace("not_complete", "not_a_reason", StringComparison.Ordinal)], expectHeader: true);
        Assert.Equal(SupportManifestAvailability.Available, SupportManifest.Parse(lines).Availability);

        static void AssertMalformed(ImmutableArray<string> malformed, bool expectHeader)
        {
            var parse = SupportManifest.Parse(malformed);
            Assert.Equal(SupportManifestAvailability.ManifestMalformed, parse.Availability);
            Assert.Same(SupportManifest.Unavailable, parse.Manifest);
            Assert.Equal(expectHeader, parse.Header is not null);
        }
    }

    [Fact]
    public void AnotherParserVersionOrGrammarDigestIsAVersionMismatchThatKeepsItsHeader()
    {
        var lines = BuiltLines();
        ImmutableArray<string> otherParser = [lines[0].Replace(OracleCompilation.ParserVersion, "oracle-parser-0", StringComparison.Ordinal), .. lines[1..]];
        ImmutableArray<string> otherGrammar = [lines[0].Replace(OracleCompilation.GrammarDigest, new string('0', 64), StringComparison.Ordinal), .. lines[1..]];

        var parser = SupportManifest.Parse(otherParser);
        var grammar = SupportManifest.Parse(otherGrammar);

        Assert.Equal(SupportManifestAvailability.ManifestVersionMismatch, parser.Availability);
        Assert.Equal("oracle-parser-0", parser.Header!.ParserVersion);
        Assert.Same(SupportManifest.Unavailable, parser.Manifest);
        Assert.Equal(SupportManifestAvailability.ManifestVersionMismatch, grammar.Availability);
        Assert.Equal(new string('0', 64), grammar.Header!.GrammarDigest);
    }

    [Fact]
    public void AssessGivesEachState()
    {
        var manifest = SupportManifest.FromRows([SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered)]);

        var current = manifest.Assess(Bear);
        Assert.Equal(SupportAssessmentState.Current, current.State);
        Assert.Equal(SupportTiers.Covered, current.Tier);
        Assert.Empty(current.TierReasons);
        Assert.Equal(CanonicalWriter.BytesOf(OracleCompiler.Compile(Bear).Capability!), CanonicalWriter.BytesOf(current.Capability!));

        Assert.Equal(SupportAssessmentState.NotAssessed, manifest.Assess(Bear with { OracleCardId = "00000000-0000-0000-0000-000000000009" }).State);
        var unavailable = SupportManifest.Unavailable.Assess(Bear);
        Assert.Equal(SupportAssessmentState.Unavailable, unavailable.State);
        Assert.Null(unavailable.Tier);
        Assert.NotNull(unavailable.Capability);
        Assert.False(SupportManifest.Unavailable.IsAvailable);
        Assert.Null(SupportManifest.Unavailable.Header);
    }

    [Fact]
    public void AChangeTheAssessmentComparesMakesTheCardStale()
    {
        var manifest = SupportManifest.FromRows([SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered)]);

        // Text, tree, outcome, records (cost and stats), and face count each differ from the row.
        CatalogCardFacts[] changed =
        [
            Bear with { OracleText = "Flying" },
            Bear with { Keywords = ["Flying"] },
            Bear with { PayloadManaCost = "{2}{G}" },
            Bear with { Power = "3" },
            Bear with { CardFaces = [new CatalogCardFace { Name = "Test Bear", TypeLine = "Creature — Bear", ManaCost = "{1}{G}", OracleText = "" }, new CatalogCardFace { Name = "Back" }] },
        ];

        Assert.All(changed, card =>
        {
            var assessment = manifest.Assess(card);
            Assert.Equal(SupportAssessmentState.Stale, assessment.State);
            Assert.Null(assessment.Tier);
            Assert.Empty(assessment.TierReasons);
        });
    }

    [Fact]
    public void LegalitiesChangeTheInputDigestButNotTheAssessment()
    {
        var manifest = SupportManifest.FromRows([SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered)]);
        var legal = Bear with { Legalities = SortedKeyed.From([KeyValuePair.Create("commander", "legal")]) };

        Assert.NotEqual(manifest.Rows[Bear.OracleCardId].InputDigest, SupportManifestRows.FromCompilation(legal, SupportTiers.Covered).InputDigest);
        Assert.Equal(SupportAssessmentState.Current, manifest.Assess(legal).State);
        Assert.Equal(SupportAssessmentState.Current, manifest.Assess(legal with { Legalities = SortedKeyed.Empty<string>() }).State);
    }

    [Fact]
    public void FromRowsAndFromCompilationRefuseRowsThatCannotBeTrue()
    {
        var bear = SupportManifestRows.FromCompilation(Bear, SupportTiers.Covered);

        Assert.Throws<ArgumentException>(() => SupportManifestRows.FromCompilation(Split, SupportTiers.Covered));
        Assert.Throws<ArgumentException>(() => SupportManifestRows.FromCompilation(Split, SupportTiers.Verified));
        Assert.Throws<ArgumentException>(() => SupportManifestRows.FromCompilation(Bear, "famous"));
        Assert.Equal("failed", SupportManifestRows.FromCompilation(Split, SupportTiers.NotSupported).Outcome);
        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([bear, bear]));
        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([bear with { RecordsDigest = null }]));
        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([bear with { Faces = [] }]));
        Assert.Throws<ArgumentException>(() => SupportManifest.FromRows([bear with { TierReasons = [new SupportTierReason("famous", null)] }]));

        var manifest = SupportManifest.FromRows([bear, SupportManifestRows.FromCompilation(Split, SupportTiers.NotSupported)]);
        Assert.True(manifest.IsAvailable);
        Assert.Null(manifest.Header!.Source);
        Assert.Equal((2L, 3L, SupportManifest.Format), (manifest.Header.Cards, manifest.Header.Rows, manifest.Header.Format));
        Assert.Equal(1, manifest.Header.TierCounts[SupportTiers.Covered]);
    }

    [Theory]
    [InlineData("{}", "{}")]
    [InlineData(" { \"b\" : [1, -2, true, false, null], \"a\" : \"x\" } ", "{\"a\":\"x\",\"b\":[1,-2,true,false,null]}")]
    [InlineData("\"\\\"\\\\\\/\\b\\f\\n\\r\\t\\u00e9\\ud83d\\ude00\"", "\"\\\"\\\\/\\b\\f\\n\\r\\t\\u00e9\\ud83d\\ude00\"")]
    [InlineData("[[]]", "[[]]")]
    public void TheLineReaderAcceptsJsonValues(string line, string canonical)
    {
        var value = SupportManifestJson.TryParse(line);

        Assert.NotNull(value);
        Assert.Equal(System.Text.Encoding.UTF8.GetString(CanonicalWriter.Write(SupportManifestJson.TryParse(canonical)!)), System.Text.Encoding.UTF8.GetString(CanonicalWriter.Write(value)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"a\":1,}")]
    [InlineData("[1,]")]
    [InlineData("{\"a\":1,\"a\":2}")]
    [InlineData("1.5")]
    [InlineData("1e3")]
    [InlineData("01")]
    [InlineData("-")]
    [InlineData("1234567890123456789")]
    [InlineData("\"\\ud800\"")]
    [InlineData("\"\\x\"")]
    [InlineData("\"\\u12\"")]
    [InlineData("\"tab\there\"")]
    [InlineData("tru")]
    [InlineData("{} {}")]
    [InlineData("[[[[[[[[[[[]]]]]]]]]]]")]
    [InlineData("{1:2}")]
    public void TheLineReaderRefusesWhatIsNotOneWellFormedValue(string line) => Assert.Null(SupportManifestJson.TryParse(line));

    /// <summary>A Complete vanilla creature.</summary>
    internal static CatalogCardFacts Bear { get; } = new()
    {
        OracleCardId = "00000000-0000-0000-0000-000000000001",
        Name = "Test Bear",
        Layout = "normal",
        PayloadTypeLine = "Creature — Bear",
        PayloadManaCost = "{1}{G}",
        OracleText = "",
        Power = "2",
        Toughness = "2",
    };

    /// <summary>A split card, which fails per face.</summary>
    internal static CatalogCardFacts Split { get; } = new()
    {
        OracleCardId = "00000000-0000-0000-0000-000000000002",
        Name = "Fire // Ice",
        Layout = "split",
        PayloadTypeLine = "Instant // Instant",
        CardFaces = [new CatalogCardFace { Name = "Fire", TypeLine = "Instant", OracleText = "Scry 1." }, new CatalogCardFace { Name = "Ice", TypeLine = "Instant", OracleText = "Scry 2." }],
    };

    /// <summary>The builder's lines for the bear and the split card: a header and three face rows.</summary>
    private static ImmutableArray<string> BuiltLines() => SupportManifestBuilder.Build(
        [Bear, Split],
        new SupportManifestSource { Kind = SupportManifestSource.Seed, CardsSha256 = new string('a', 64), ManifestSha256 = new string('b', 64) },
        [],
        new Dictionary<string, Verified.VerifiedCase>(StringComparer.Ordinal)).Manifest.Lines;
}
