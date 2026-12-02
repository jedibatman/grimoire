using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The rules support read's reference data against the committed files: the seed manifest, the
/// embedded capability taxonomy, the published reason sets, and the seed cards the manifest's
/// spans index (report-engine-coverage design Decisions 1, 2, and 4). No database.
/// </summary>
public sealed class RulesSupportReferenceDataTests
{
    private static readonly Lazy<SupportManifest> Committed = new(static () =>
    {
        var parse = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath));
        Assert.Equal(SupportManifestAvailability.Available, parse.Availability);
        return parse.Manifest;
    });

    [Theory]
    [InlineData(CatalogSupportManifestAvailability.Available, null)]
    [InlineData(CatalogSupportManifestAvailability.ManifestMissing, "manifest_missing")]
    [InlineData(CatalogSupportManifestAvailability.ManifestMalformed, "manifest_malformed")]
    [InlineData(CatalogSupportManifestAvailability.ManifestVersionMismatch, "manifest_version_mismatch")]
    public void EachLoaderStateMapsToItsReason(CatalogSupportManifestAvailability availability, string? reason)
    {
        Assert.Equal(reason, RulesSupportUnavailableReasons.ForManifest(availability));
        if (reason is not null)
        {
            Assert.Contains(reason, (IReadOnlySet<string>)RulesSupportUnavailableReasons.All);
        }
    }

    [Fact]
    public void EveryLoaderStateIsMapped()
    {
        Assert.Equal(
            ["manifest_malformed", "manifest_missing", "manifest_version_mismatch", "snapshot_failed"],
            RulesSupportUnavailableReasons.All.Order(StringComparer.Ordinal));
        Assert.All(Enum.GetValues<CatalogSupportManifestAvailability>(), static availability =>
            Assert.Equal(availability == CatalogSupportManifestAvailability.Available, RulesSupportUnavailableReasons.ForManifest(availability) is null));
    }

    [Fact]
    public void TheCommittedManifestIsCurrentForThisLibrary()
    {
        Assert.Equal(OracleCompilation.ParserVersion, Committed.Value.Header!.ParserVersion);
        Assert.Equal(OracleCompilation.GrammarDigest, Committed.Value.Header!.GrammarDigest);
    }

    [Fact]
    public void TheWireTokensEqualTheCommittedHeaderKeys()
    {
        var header = Committed.Value.Header!;

        Assert.Equal(header.TierCounts.Keys.Order(StringComparer.Ordinal), RulesSupportTiers.All.Order(StringComparer.Ordinal));
        Assert.Equal(header.OutcomeCounts.Keys.Order(StringComparer.Ordinal), RulesSupportOutcomes.All.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheAssessmentTokensCoverEveryState()
    {
        Assert.Equal("current", RulesSupportAssessments.ToToken(SupportAssessmentState.Current));
        Assert.Equal("stale", RulesSupportAssessments.ToToken(SupportAssessmentState.Stale));
        Assert.Equal("not_assessed", RulesSupportAssessments.ToToken(SupportAssessmentState.NotAssessed));
        Assert.Null(RulesSupportAssessments.ToToken(SupportAssessmentState.Unavailable));
        Assert.Equal(4, Enum.GetValues<SupportAssessmentState>().Length);
    }

    [Fact]
    public void TheEmbeddedTaxonomyHoldsEveryCapabilityTheCommittedManifestNames()
    {
        var taxonomy = CapabilityTaxonomy.Embedded;
        var named = Committed.Value.Rows.Values
            .SelectMany(static row => row.Faces)
            .SelectMany(static face => face.Reasons)
            .Select(static reason => reason.Capability)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(128, taxonomy.Capabilities.Count);
        Assert.NotEmpty(named);
        Assert.All(named, capability => Assert.True(taxonomy.Find(capability) is not null, $"{capability} is not in the embedded taxonomy."));
        Assert.All(taxonomy.Capabilities.Values, static capability =>
        {
            Assert.NotEmpty(capability.Name);
            Assert.All(capability.Rules, static rule => Assert.Matches("^[0-9]{3}(\\.[0-9]+[a-z]?)?$", rule));
        });
        Assert.Equal("Trample", taxonomy.Find("cap.trample")!.Name);
    }

    [Fact]
    public void TheEmbeddedTaxonomyEqualsTheCommittedFile()
    {
        using var file = File.OpenRead(Path.Combine(IngestionTestSupport.RepositoryRoot(), "scripts", "rules-coverage", "data", "capability-taxonomy.json"));
        var committed = CapabilityTaxonomy.Parse(file);

        Assert.Equal(
            committed.Capabilities.Values.OrderBy(static capability => capability.Id, StringComparer.Ordinal).Select(Render),
            CapabilityTaxonomy.Embedded.Capabilities.Values.OrderBy(static capability => capability.Id, StringComparer.Ordinal).Select(Render));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"schema\":\"capability-taxonomy-v2\",\"capabilities\":[]}")]
    [InlineData("{\"schema\":\"capability-taxonomy-v1\",\"capabilities\":[{\"id\":\"cap.a\",\"name\":\"A\",\"kind\":\"mechanic\"}]}")]
    [InlineData("{\"schema\":\"capability-taxonomy-v1\",\"capabilities\":[{\"id\":\"cap.a\",\"name\":\"\",\"kind\":\"mechanic\",\"rules\":[]}]}")]
    [InlineData("{\"schema\":\"capability-taxonomy-v1\",\"capabilities\":[{\"id\":\"cap.a\",\"name\":\"A\",\"kind\":\"mechanic\",\"rules\":[1]}]}")]
    [InlineData("{\"schema\":\"capability-taxonomy-v1\",\"capabilities\":[{\"id\":\"cap.a\",\"name\":\"A\",\"kind\":\"k\",\"rules\":[]},{\"id\":\"cap.a\",\"name\":\"B\",\"kind\":\"k\",\"rules\":[]}]}")]
    public void ATaxonomyThatIsNotOneIsRejected(string json)
    {
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));

        Assert.Throws<InvalidDataException>(() => CapabilityTaxonomy.Parse(stream));
    }

    [Fact]
    public void EveryPublishedCodeHasALabelAndNoOtherCodeDoes()
    {
        var published = SupportTierReasons.All
            .Concat(CompilationReasons.All)
            .Concat(CapabilityUnsupportedReasons.All)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(28, published.Count);
        Assert.Equal(published.Order(StringComparer.Ordinal), RulesSupportLabels.Codes.Keys.Order(StringComparer.Ordinal));
        Assert.All(RulesSupportLabels.Codes.Values, static label => Assert.False(string.IsNullOrWhiteSpace(label)));
        Assert.Equal("Text the parser does not understand yet", RulesSupportLabels.ForCode(CompilationReasons.UnmappedSpan));
        Assert.Equal("an_unknown_code", RulesSupportLabels.ForCode("an_unknown_code"));
    }

    [Theory]
    [InlineData("subtype:Vehicle", "Not modeled yet: Subtype Vehicle")]
    [InlineData("supertype:Snow", "Not modeled yet: Supertype Snow")]
    [InlineData("card_type:Battle", "Not modeled yet: Card type Battle")]
    [InlineData("card_shape", "Not modeled yet: Card shape")]
    [InlineData("power_toughness", "Not modeled yet: Power and toughness")]
    [InlineData("mana_cost", "Not modeled yet: Mana cost")]
    [InlineData("unknown_prefix:Thing", "Not modeled yet: unknown_prefix:Thing")]
    public void CharacteristicDetailsAreLabelledByTheirPrefix(string detail, string label)
    {
        Assert.Equal(label, RulesSupportLabels.ForCharacteristic(detail));
    }

    [Theory]
    [InlineData("devoid", "Keyword the engine cannot run yet: Devoid")]
    [InlineData("first strike", "Keyword the engine cannot run yet: First Strike")]
    public void KeywordsAreLabelledInTitleCase(string keyword, string label)
    {
        Assert.Equal(label, RulesSupportLabels.ForKeyword(keyword));
    }

    [Fact]
    public void EveryCharacteristicPrefixTheCommittedManifestUsesHasALabel()
    {
        var prefixes = Committed.Value.Rows.Values
            .SelectMany(static row => row.Faces)
            .SelectMany(static face => face.Reasons)
            .Where(static reason => reason.Code == CompilationReasons.CharacteristicNotModeled && reason.Capability is null && reason.Detail is not null)
            .Select(static reason => reason.Detail!.Split(':')[0])
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(prefixes);
        Assert.Subset(RulesSupportLabels.CharacteristicPrefixes.Keys.ToHashSet(StringComparer.Ordinal), prefixes);
    }

    /// <summary>
    /// For every span reason in the committed manifest, the span falls inside the text Catalog's
    /// stored-faces rule picks for that face from the card's first seed print, mapped through the
    /// server's facts path, so every excerpt is the text the compiler read.
    /// </summary>
    [Fact]
    public void EverySpanFallsInsideTheStoredTextCatalogPicksForItsFace()
    {
        var manifest = Committed.Value;
        var cards = RulesSupportSeed.FirstPrintRows()
            .Select(static row => RulesSupportFacts.From(CatalogDeckCards.Facts(row, legalitiesWithheld: false)))
            .ToDictionary(static facts => facts.OracleCardId, StringComparer.Ordinal);
        var spans = 0;

        foreach (var row in manifest.Rows.Values)
        {
            var facts = cards[row.OracleId];
            foreach (var face in row.Faces)
            {
                var (_, text) = CardRulesSupport.StoredFace(facts, face.Index);
                foreach (var reason in face.Reasons.Where(static reason => reason.Start is not null))
                {
                    spans++;
                    Assert.True(
                        CardRulesSupport.Excerpt(text, reason.Start, reason.End) is not null,
                        $"{row.Name} face {face.Index}: [{reason.Start}, {reason.End}) is outside its stored text.");
                }
            }
        }

        Assert.True(spans > 40_000, $"Only {spans} spans were checked.");
    }

    [Theory]
    [InlineData("Flying", 0, 6, "Flying")]
    [InlineData("Flying", 2, 2, "")]
    [InlineData("Flying", 3, 7, null)]
    [InlineData(null, 0, 1, null)]
    public void AnExcerptIsTheSpanOfTheStoredTextOrNull(string? text, int start, int end, string? excerpt)
    {
        Assert.Equal(excerpt, CardRulesSupport.Excerpt(text, start, end));
    }

    [Fact]
    public void ASpanlessReasonHasNoExcerpt()
    {
        Assert.Null(CardRulesSupport.Excerpt("Flying", null, null));
    }

    [Fact]
    public void TheStoredFacesRuleNeverBorrowsTheCardText()
    {
        var single = new CatalogCardFacts { OracleCardId = "a", Name = "Single", OracleText = "Flying" };
        var split = new CatalogCardFacts
        {
            OracleCardId = "b",
            Name = "Left // Right",
            OracleText = "Card text",
            CardFaces = [new CatalogCardFace { Name = "Left", OracleText = "Draw a card." }, new CatalogCardFace { Name = "Right" }],
        };

        Assert.Equal(("Single", "Flying"), CardRulesSupport.StoredFace(single, 0));
        Assert.Equal((null, null), CardRulesSupport.StoredFace(single, 1));
        Assert.Equal(("Left", "Draw a card."), CardRulesSupport.StoredFace(split, 0));
        Assert.Equal(("Right", null), CardRulesSupport.StoredFace(split, 1));
        Assert.Equal((null, null), CardRulesSupport.StoredFace(split, 2));
    }

    private static string Render(TaxonomyCapability capability) =>
        $"{capability.Id}|{capability.Name}|{capability.Kind}|{string.Join(',', capability.Rules)}";
}
