using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Capabilities;

/// <summary>Requirement classification and the mechanic grouping of unsupported cards.</summary>
public sealed class CapabilityCoverageTests
{
    [Fact]
    public void ClassifiesModalFaceTextWithoutChangingSupport()
    {
        var snapshot = Snapshot("Defacing Duskmage // Vandal's Edit", ["capability_not_authored"]) with
        {
            Layout = "modal_dfc",
            FaceNames = ["Defacing Duskmage", "Vandal's Edit"],
            OracleText = "Menace\n\nWhen this creature enters, target opponent loses 2 life.\n\n//\n\nDestroy target enchantment.",
            FaceOracleTexts = ["Menace", "Destroy target enchantment."],
            Keywords = ["Menace"],
        };

        AssertCodes(
            CapabilityClassifier.RequirementsFor(snapshot),
            ["capability_not_authored", "multi_face_card", "keyword_ability", "triggered_ability", "targeting", "life_gain_loss", "removal_effect"]);
        Assert.Equal(SupportStatus.Unsupported, snapshot.SupportStatus);
    }

    [Fact]
    public void ClassifiesCountersProliferateStationTokensAndChoices()
    {
        var snapshot = Snapshot("Station Engine", ["capability_not_authored"]) with
        {
            OracleText = "Station (Tap another creature you control: Put charge counters on this artifact.)\n" +
                "Whenever you proliferate, create a 1/1 colorless Robot artifact creature token.\nChoose one or both.",
            CardTypes = ["Artifact"],
        };

        AssertCodes(
            CapabilityClassifier.RequirementsFor(snapshot),
            ["station", "triggered_ability", "modal_choice", "token_creation", "proliferate", "counter_manipulation"]);
    }

    [Fact]
    public void ClassifiesNonbasicManaReplacementSearchShuffleAndDraw()
    {
        var snapshot = Snapshot("Command Tower", ["capability_not_authored"]) with
        {
            OracleText = "This land enters tapped.\n{T}: Add one mana of any color in your commander's color identity.\n" +
                "Search your library for a basic land card, reveal it, then shuffle. Draw a card.",
            CardTypes = ["Land"],
            IsLand = true,
            IsBasicLand = false,
        };

        AssertCodes(
            CapabilityClassifier.RequirementsFor(snapshot),
            ["nonbasic_mana_source", "activated_ability", "mana_ability", "replacement_or_prevention", "search_library", "shuffle_library", "card_draw"]);
    }

    [Fact]
    public void ClassifiesGoadVotingStaticModifiersAndNonTapActivatedAbilities()
    {
        var snapshot = Snapshot("Political Automaton", ["capability_not_authored"]) with
        {
            OracleText = PoliticalText,
            Keywords = ["Flying"],
        };

        var requirements = CapabilityClassifier.RequirementsFor(snapshot);

        AssertCodes(requirements, ["political_choice", "goad", "static_modifier", "activated_ability", "sacrifice", "card_draw"]);
        var activated = Assert.Single(requirements, static requirement => requirement.Code == "activated_ability");
        Assert.Equal("low", activated.Confidence);
        Assert.Equal(RulesValue.List("colon_clause"), activated.Details.Entries["matched"]);
    }

    [Theory]
    [InlineData("Pay 2 life: Draw a card.", true)]
    [InlineData("Pay 2 life:\tDraw a card.", true)]
    [InlineData("Pay 2 life: Draw a card.", true)]
    [InlineData("Pay 2 life: Draw a card.", true)]
    [InlineData("Pay 2 life:Draw a card.", false)]
    [InlineData(": Draw a card.", false)]
    public void ColonClausesNeedTextBeforeTheColonAndWhitespaceAfterIt(string oracleText, bool activated)
    {
        var snapshot = Snapshot("Colon Relic", ["capability_not_authored"]) with { OracleText = oracleText };

        var requirement = CapabilityClassifier.RequirementsFor(snapshot).SingleOrDefault(static requirement => requirement.Code == "activated_ability");

        Assert.Equal(activated, requirement is not null);
        if (requirement is not null)
        {
            Assert.Equal(("low", RulesValue.List("colon_clause")), (requirement.Confidence, requirement.Details.Entries["matched"]));
        }
    }

    [Fact]
    public void ClassifiesAttachmentSubtypesAndVehiclesAsBlockedMechanics()
    {
        var aura = Snapshot("Test Aura", []) with { CardTypes = ["Enchantment"], Subtypes = ["Aura"] };
        var fortification = Snapshot("Test Fortification", []) with { CardTypes = ["Artifact"], Subtypes = ["Fortification"] };
        var vehicle = Snapshot("Test Vehicle", []) with { CardTypes = ["Artifact"], Subtypes = ["Vehicle"] };

        AssertOnly(aura, "attachment", "attachment", "Aura");
        AssertOnly(fortification, "attachment", "attachment", "Fortification");
        AssertOnly(vehicle, "vehicle", "vehicle", "Vehicle");
    }

    [Fact]
    public void KeepsCatalogDataBlockersExplicit()
    {
        var snapshot = Snapshot("Unknown Relic", ["missing_type_line"]) with { TypeLine = null };

        var requirement = Assert.Single(CapabilityClassifier.RequirementsFor(snapshot));
        Assert.Equal("missing_type_line", requirement.Code);
        Assert.Equal("support_status", requirement.Category);
        Assert.Equal("unsupported_reason", requirement.Source);
    }

    [Fact]
    public void GroupsUnsupportedCardsByMechanicRequirement()
    {
        var snapshot = CardSnapshotNormalizer.Normalize(new CatalogCardFacts
        {
            OracleCardId = "political-commander",
            Name = "Political Commander",
            PayloadName = "Political Commander",
            PayloadTypeLine = "Legendary Creature - Human Advisor",
            PayloadManaCost = "{1}{U}",
            Cmc = 2,
            OracleText = PoliticalText,
            ColorIdentity = ["U"],
            Power = "2",
            Toughness = "2",
        });
        var capability = CapabilityBundle.Build([snapshot], "test-v1", true, CapabilityTestSupport.BuiltAt).CardsByOracleId[snapshot.OracleCardId];
        var card = new CoverageCard
        {
            OracleCardId = snapshot.OracleCardId,
            Name = snapshot.Name,
            SupportStatus = capability.SupportStatus,
            TypeLine = snapshot.TypeLine,
            CardTypes = snapshot.CardTypes,
            Subtypes = snapshot.Subtypes,
            Reasons = capability.UnsupportedReasons,
            Requirements = CapabilityClassifier.RequirementsFor(snapshot),
        };

        Assert.Equal(SupportStatus.Unsupported, card.SupportStatus);
        Assert.Equal(["Creature"], card.CardTypes);
        Assert.Contains("capability_not_authored", card.Reasons);
        AssertCodes(
            card.Requirements,
            ["capability_not_authored", "goad", "political_choice", "static_modifier", "activated_ability", "sacrifice", "card_draw"]);

        var groups = CoverageGrouping.Group([card]);

        Assert.Equal(groups.OrderBy(static group => (group.Category, group.Code), TupleOrdinal).Select(static group => group.Code), groups.Select(static group => group.Code));
        var staticGroup = Assert.Single(groups, static group => group.Code == "static_modifier");
        Assert.Equal(1, staticGroup.Count);
        Assert.Equal([KeyValuePair.Create("Creature", 1L)], staticGroup.CardTypeCounts);
        Assert.Equal([KeyValuePair.Create("unsupported", 1L)], staticGroup.SupportStatusCounts);
        var grouped = Assert.Single(staticGroup.Cards);
        Assert.Equal("Political Commander", grouped.Name);
        Assert.Equal(["Creature"], grouped.CardTypes);
        Assert.Equal(SupportStatus.Unsupported, grouped.SupportStatus);
        Assert.Empty(grouped.Requirements);
    }

    [Fact]
    public void GroupsSeveralCardsWithCountsCardOrderAndTheHighestConfidence()
    {
        static CapabilityRequirement Requirement(string code, string category, string confidence) =>
            new() { Code = code, Category = category, Confidence = confidence };
        var zebra = new CoverageCard
        {
            OracleCardId = "z-1",
            Name = "zebra Relic",
            SupportStatus = SupportStatus.Unsupported,
            CardTypes = ["Artifact"],
            Requirements = [Requirement("sacrifice", "zone_change", "medium"), Requirement("card_draw", "card_flow", "low")],
        };
        var apple = new CoverageCard
        {
            OracleCardId = "a-1",
            Name = "Apple Golem",
            SupportStatus = SupportStatus.Unsupported,
            CardTypes = ["Artifact", "Creature"],
            Requirements = [Requirement("sacrifice", "zone_change", "high")],
        };
        var unknown = new CoverageCard { OracleCardId = "u-1", Requirements = [Requirement("sacrifice", "zone_change", "low")] };

        var groups = CoverageGrouping.Group([zebra, apple, unknown, apple]);

        Assert.Equal(["card_draw", "sacrifice"], groups.Select(static group => group.Code));
        Assert.Equal((1L, "low"), (groups[0].Count, groups[0].Confidence));
        var sacrifice = groups[1];
        Assert.Equal((3L, "high"), (sacrifice.Count, sacrifice.Confidence));
        Assert.Equal(["u-1", "a-1", "z-1"], sacrifice.Cards.Select(static card => card.OracleCardId));
        Assert.Equal([KeyValuePair.Create("Artifact", 2L), KeyValuePair.Create("Creature", 1L), KeyValuePair.Create("unknown", 1L)], sacrifice.CardTypeCounts);
        Assert.Equal([KeyValuePair.Create("unknown", 1L), KeyValuePair.Create("unsupported", 2L)], sacrifice.SupportStatusCounts);
    }

    private const string PoliticalText =
        "Each opponent votes for order or chaos. Goad each creature that attacks you.\n" +
        "Creatures you control get +1/+1 and have flying.\n{2}, Sacrifice this artifact: Draw a card.";

    private static readonly Comparer<(string, string)> TupleOrdinal = Comparer<(string, string)>.Create(static (left, right) =>
        StringComparer.Ordinal.Compare(left.Item1, right.Item1) is var first and not 0 ? first : StringComparer.Ordinal.Compare(left.Item2, right.Item2));

    private static CatalogCardSnapshot Snapshot(string name, ImmutableArray<string> reasons) => new()
    {
        OracleCardId = name.ToLowerInvariant().Replace(' ', '-'),
        Name = name,
        TypeLine = "Artifact",
        SupportStatus = SupportStatus.Unsupported,
        UnsupportedReasons = reasons,
    };

    private static void AssertCodes(ImmutableArray<CapabilityRequirement> requirements, ImmutableArray<string> expected)
    {
        var codes = requirements.Select(static requirement => requirement.Code).ToImmutableArray();
        Assert.All(expected, code => Assert.Contains(code, codes));
    }

    private static void AssertOnly(CatalogCardSnapshot snapshot, string code, string category, string subtype)
    {
        var requirement = Assert.Single(CapabilityClassifier.RequirementsFor(snapshot));
        Assert.Equal(code, requirement.Code);
        Assert.Equal(category, requirement.Category);
        Assert.Equal(RulesValue.Map(("subtype", subtype)), requirement.Details);
    }
}
