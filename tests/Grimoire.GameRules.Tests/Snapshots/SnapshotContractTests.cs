using System.Collections.Immutable;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation;

namespace Grimoire.GameRules.Tests.Snapshots;

/// <summary>Manifest, commander, card-facts, and bundle-digest contracts.</summary>
public sealed class SnapshotContractTests
{
    [Fact]
    public void RulesetManifestCarriesProvenanceWithoutRulesText()
    {
        var manifest = new RulesetManifest
        {
            RulesVersion = "synthetic-rules",
            EffectiveDate = new DateOnly(2026, 4, 17),
            SourceKind = "url",
            SourceUri = "https://example.invalid/rules.txt",
            SourceSha256 = new string('a', 64),
            ParserVersion = "ruleset-parser-v1",
            Status = "completed",
            RuleCount = 903,
            HeadingCount = 12,
        };

        Assert.Equal("synthetic-rules", manifest.RulesVersion);
        Assert.Equal(903, manifest.RuleCount);
        Assert.DoesNotContain(typeof(RulesetManifest).GetProperties(), static property => property.Name is "Body" or "Text");
    }

    [Fact]
    public void DeckCommanderCarriesItsCardAndDesignation()
    {
        var commander = new DeckCommander
        {
            CardId = "niv",
            CommanderDesignationId = "p1:commander:0",
            Name = "Niv-Mizzet, Parun",
            Role = "commander",
            Position = 0,
        };

        Assert.Equal("niv", commander.CardId);
        Assert.Equal("p1:commander:0", commander.CommanderDesignationId);
        Assert.Equal("Niv-Mizzet, Parun", commander.Name);
    }

    /// <summary>
    /// <see cref="CatalogCardFacts"/> is the contract a catalog-side type mirrors field for field,
    /// so its members are pinned exactly.
    /// </summary>
    [Fact]
    public void CatalogCardFactsMembersArePinned()
    {
        Assert.Equal(
            [
                "OracleCardId: String (required)",
                "Name: String (required)",
                "FaceNames: ImmutableArray<String>?",
                "Layout: String?",
                "OracleText: String?",
                "Power: String?",
                "Toughness: String?",
                "Loyalty: String?",
                "Defense: String?",
                "Keywords: ImmutableArray<String>?",
                "ColorIdentity: ImmutableArray<String>?",
                "Legalities: ImmutableSortedDictionary<String, String>?",
                "Cmc: Decimal?",
                "PayloadName: String?",
                "PayloadManaCost: String?",
                "PayloadTypeLine: String?",
                "CardFaces: ImmutableArray<CatalogCardFace>?",
            ],
            Members(typeof(CatalogCardFacts)));
        Assert.Equal(
            ["Name: String?", "ManaCost: String?", "TypeLine: String?", "OracleText: String?"],
            Members(typeof(CatalogCardFace)));
    }

    [Fact]
    public void BundleDigestBindsItsInputsAndTheEngineContract()
    {
        var bundle = new SnapshotBundle { Ruleset = Ruleset("rules-1") };

        Assert.Matches("^[0-9a-f]{64}$", bundle.Digest());
        Assert.Equal(bundle.Digest(), new SnapshotBundle { Ruleset = Ruleset("rules-1") }.Digest());
        Assert.NotEqual(bundle.Digest(), new SnapshotBundle { Ruleset = Ruleset("rules-2") }.Digest());
        Assert.NotEqual(bundle.Digest(), new SnapshotBundle().Digest());
        Assert.Equal("rules-engine-4", bundle.EngineVersion);
        Assert.Equal("sha256-rank-v1", bundle.ShuffleAlgorithm);
    }

    [Fact]
    public void BundleDigestHashesTheEngineVersionAndShuffleAlgorithm()
    {
        var bundle = new SnapshotBundle { Ruleset = Ruleset("rules-1") };
        var canonical = Encoding.UTF8.GetString(CanonicalWriter.BytesOf(bundle));
        string DigestOf(string bundleJson) =>
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("[\"bundle\"," + bundleJson + "]")));

        Assert.EndsWith(",\"engineVersion\":\"rules-engine-4\",\"shuffleAlgorithm\":\"sha256-rank-v1\"}", canonical, StringComparison.Ordinal);
        Assert.Equal(bundle.Digest(), DigestOf(canonical));
        Assert.NotEqual(bundle.Digest(), DigestOf(canonical.Replace("\"rules-engine-4\"", "\"rules-engine-5\"", StringComparison.Ordinal)));
        Assert.NotEqual(bundle.Digest(), DigestOf(canonical.Replace("\"sha256-rank-v1\"", "\"sha256-rank-v2\"", StringComparison.Ordinal)));
    }

    [Fact]
    public void BuildingABundleTwiceWithTheSameInputsAndBuildTimeGivesTheSameDigest()
    {
        ImmutableArray<CatalogCardFacts> facts =
        [
            new CatalogCardFacts { OracleCardId = "forest", Name = "Forest", PayloadTypeLine = "Basic Land — Forest" },
            new CatalogCardFacts { OracleCardId = "relic", Name = "Relic", PayloadTypeLine = "Artifact" },
        ];
        var manifest = CompiledTestCards.Manifest(SupportTiers.Covered, facts);
        var builtAt = new DateTimeOffset(2026, 11, 24, 9, 30, 0, TimeSpan.FromHours(-5));
        string DigestOf(DateTimeOffset at) =>
            new SnapshotBundle { Capabilities = CapabilityBundle.Compile(facts, manifest, at) }.Digest();

        Assert.Equal(DigestOf(builtAt), DigestOf(builtAt));
        Assert.Equal(DigestOf(builtAt), DigestOf(builtAt.ToUniversalTime()));
        Assert.NotEqual(DigestOf(builtAt), DigestOf(builtAt.AddSeconds(1)));
    }

    [Fact]
    public void BundleDigestIgnoresTheOffsetOfAnEqualInstant()
    {
        var utc = new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero);
        var shifted = utc.ToOffset(TimeSpan.FromHours(9));

        var first = new SnapshotBundle { Capabilities = Capabilities(utc) };
        var second = new SnapshotBundle { Capabilities = Capabilities(shifted) };

        Assert.Equal(TimeSpan.Zero, second.Capabilities!.BuiltAt.Offset);
        Assert.Equal(first.Digest(), second.Digest());
        Assert.NotEqual(first.Digest(), new SnapshotBundle { Capabilities = Capabilities(utc.AddTicks(1)) }.Digest());
    }

    [Fact]
    public void KeyedInputsRefuseNull()
    {
        Assert.Throws<ArgumentNullException>(() => new CatalogCardSnapshot { OracleCardId = "c", Name = "C", Legalities = null! });
        Assert.Throws<ArgumentNullException>(() => new CatalogManifest { Version = "v", CardsByOracleId = null! });
        Assert.Throws<ArgumentNullException>(() => Capabilities(DateTimeOffset.UnixEpoch) with { CardsByOracleId = null! });
    }

    private static RulesetManifest Ruleset(string version) => new()
    {
        RulesVersion = version,
        SourceSha256 = new string('b', 64),
        ParserVersion = "structural-v1",
    };

    private static CapabilityBundle Capabilities(DateTimeOffset builtAt) => new()
    {
        Version = "capabilities-1",
        UnsupportedCardIds = ["card-1"],
        BuiltAt = builtAt,
    };

    private static string[] Members(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(static property => property.Name != "EqualityContract")
            .OrderBy(static property => property.MetadataToken)
            .Select(static property =>
                $"{property.Name}: {Describe(property)}{(property.IsDefined(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute)) ? " (required)" : string.Empty)}"),
    ];

    private static string Describe(PropertyInfo property)
    {
        var nullable = new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable;
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        var name = type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(static argument => argument.Name))}>"
            : type.Name;
        return nullable ? name + "?" : name;
    }
}
