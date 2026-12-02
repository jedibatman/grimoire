using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;
using Grimoire.GameRules.Tests.Compilation;
using Grimoire.GameRules.Tests.Support;
using static Grimoire.GameRules.Tests.Capabilities.CapabilityTestSupport;

namespace Grimoire.GameRules.Tests.Snapshots;

/// <summary>
/// Catalog facts normalize into engine-facing snapshots, and a bundle compiled with a covered test
/// manifest grants basic lands and keeps the snapshot's catalog blockers.
/// </summary>
public sealed class CardSnapshotNormalizerTests
{
    [Fact]
    public void NormalizesABasicLandIntoASupportedSnapshotAndCapability()
    {
        var facts = new CatalogCardFacts
        {
            OracleCardId = "island",
            Name = "Island",
            PayloadName = "Island",
            PayloadTypeLine = "Basic Land — Island",
            Cmc = 0,
            ColorIdentity = [],
        };
        var snapshot = CardSnapshotNormalizer.Normalize(facts);
        var bundle = CompiledTestCards.Compile(SupportTiers.Covered, facts);
        var capability = bundle.CardsByOracleId["island"];

        Assert.Equal("island", snapshot.OracleCardId);
        Assert.Equal("Basic Land — Island", snapshot.TypeLine);
        Assert.Equal(["Basic"], snapshot.Supertypes);
        Assert.Equal(["Land"], snapshot.CardTypes);
        Assert.Equal(["Island"], snapshot.Subtypes);
        Assert.True(snapshot.IsBasicLand);
        Assert.True(snapshot.IsLand);
        Assert.Equal(["U"], snapshot.ProducedManaColors);
        Assert.Equal(SupportStatus.Supported, snapshot.SupportStatus);
        Assert.Empty(snapshot.UnsupportedReasons);

        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        Assert.Equal(Json([TapFor(Mana("U"))]), Json(capability.Abilities));
        Assert.Empty(bundle.UnsupportedCardIds);
    }

    [Theory]
    [InlineData("Plains", "Basic Land — Plains", "W")]
    [InlineData("Island", "Basic Land — Island", "U")]
    [InlineData("Swamp", "Basic Land — Swamp", "B")]
    [InlineData("Mountain", "Basic Land — Mountain", "R")]
    [InlineData("Forest", "Basic Land — Forest", "G")]
    [InlineData("Wastes", "Basic Land", "C")]
    [InlineData("Snow-Covered Forest", "Basic Snow Land — Forest", "G")]
    [InlineData("Snow-Covered Wastes", "Basic Snow Land", "C")]
    public void EveryBasicLandTapsForItsColor(string name, string typeLine, string color)
    {
        var facts = new CatalogCardFacts
        {
            OracleCardId = name,
            Name = name,
            PayloadName = name,
            PayloadTypeLine = typeLine,
            Cmc = 0,
        };
        var snapshot = CardSnapshotNormalizer.Normalize(facts);
        var capability = CompiledTestCards.Compile(SupportTiers.Covered, facts).CardsByOracleId[name];

        Assert.True(snapshot.IsBasicLand);
        Assert.Equal([color], snapshot.ProducedManaColors);
        Assert.Equal(SupportStatus.Supported, snapshot.SupportStatus);
        Assert.Empty(snapshot.UnsupportedReasons);
        Assert.Equal(SupportStatus.Supported, capability.SupportStatus);
        Assert.Equal(Json([TapFor(Mana(color))]), Json(capability.Abilities));
    }

    [Theory]
    [InlineData("2.9", 2L)]
    [InlineData("-1", null)]
    [InlineData("79228162514264337593543950335", null)]
    public void TruncatesTheManaValueAndRejectsNegativeOrOutOfRangeValues(string cmc, long? expected)
    {
        var snapshot = CardSnapshotNormalizer.Normalize(new CatalogCardFacts
        {
            OracleCardId = "odd",
            Name = "Odd Cost",
            PayloadTypeLine = "Artifact",
            Cmc = decimal.Parse(cmc, System.Globalization.CultureInfo.InvariantCulture),
        });

        Assert.Equal(expected, snapshot.ManaValue);
    }

    [Fact]
    public void MarksALegendaryCreatureCommanderEligibleButUnsupported()
    {
        var facts = new CatalogCardFacts
        {
            OracleCardId = "niv",
            Name = "Niv-Mizzet, Parun",
            PayloadName = "Niv-Mizzet, Parun",
            PayloadManaCost = "{U}{U}{U}{R}{R}{R}",
            Cmc = 6,
            PayloadTypeLine = "Legendary Creature — Dragon Wizard",
            OracleText = "Flying",
            Keywords = ["Flying"],
            ColorIdentity = ["U", "R"],
            Power = "5",
            Toughness = "5",
            Legalities = System.Collections.Immutable.ImmutableSortedDictionary.CreateRange(
                StringComparer.Ordinal,
                [KeyValuePair.Create("commander", "legal")]),
        };
        var snapshot = CardSnapshotNormalizer.Normalize(facts);
        var bundle = CapabilityBundle.Compile([facts], SupportManifest.FromRows([]), CompiledTestCards.BuiltAt);

        Assert.True(snapshot.IsLegendary);
        Assert.True(snapshot.IsCreature);
        Assert.True(snapshot.IsCommanderEligible);
        Assert.Equal(["U", "R"], snapshot.ColorIdentity);
        Assert.Equal(6, snapshot.ManaValue);
        Assert.Equal(["{U}{U}{U}{R}{R}{R}"], snapshot.ManaCosts);
        Assert.Equal("Flying", snapshot.OracleText);
        Assert.Equal(["Flying"], snapshot.FaceOracleTexts);
        Assert.Equal("5", snapshot.Power);
        Assert.Equal("5", snapshot.Toughness);
        Assert.Equal("legal", snapshot.Legalities["commander"]);
        Assert.Equal(SupportStatus.Unsupported, snapshot.SupportStatus);
        Assert.Contains("capability_not_authored", snapshot.UnsupportedReasons);

        Assert.Equal(SupportStatus.Unsupported, bundle.CardsByOracleId["niv"].SupportStatus);
        Assert.Equal([CapabilityUnsupportedReasons.CapabilityNotAssessed], bundle.CardsByOracleId["niv"].UnsupportedReasons);
        Assert.Contains("niv", bundle.UnsupportedCardIds);
    }

    [Fact]
    public void PreservesNormalizedPerFaceRulesText()
    {
        var snapshot = CardSnapshotNormalizer.Normalize(new CatalogCardFacts
        {
            OracleCardId = "duskmage",
            Name = "Defacing Duskmage // Vandal's Edit",
            FaceNames = ["Defacing Duskmage", "Vandal's Edit"],
            Layout = "modal_dfc",
            PayloadName = "Defacing Duskmage // Vandal's Edit",
            Cmc = 4,
            ColorIdentity = ["B"],
            CardFaces =
            [
                new CatalogCardFace
                {
                    Name = "Defacing Duskmage",
                    ManaCost = "{3}{B}",
                    TypeLine = "Creature — Human Warlock",
                    OracleText = "Menace\n\nWhen this creature enters, target opponent loses 2 life.",
                },
                new CatalogCardFace
                {
                    Name = "Vandal's Edit",
                    ManaCost = "{1}{B}",
                    TypeLine = "Sorcery",
                    OracleText = "\r\nDestroy target enchantment.\r\n",
                },
            ],
        });

        Assert.Equal("modal_dfc", snapshot.Layout);
        Assert.Equal(["Defacing Duskmage", "Vandal's Edit"], snapshot.FaceNames);
        Assert.Equal(["{3}{B}", "{1}{B}"], snapshot.ManaCosts);
        Assert.Equal(
            ["Menace\n\nWhen this creature enters, target opponent loses 2 life.", "Destroy target enchantment."],
            snapshot.FaceOracleTexts);
        Assert.Equal(
            "Menace\n\nWhen this creature enters, target opponent loses 2 life.\n\n//\n\nDestroy target enchantment.",
            snapshot.OracleText);
    }

    [Fact]
    public void AnOmittedFactAndANullFactNormalizeAlike()
    {
        var omitted = new CatalogCardFacts
        {
            OracleCardId = "relic",
            Name = "Relic",
            PayloadTypeLine = "Artifact",
            CardFaces = [new CatalogCardFace { Name = "Relic" }],
        };
        var nulls = new CatalogCardFacts
        {
            OracleCardId = "relic",
            Name = "Relic",
            FaceNames = null,
            Layout = null,
            OracleText = null,
            Power = null,
            Toughness = null,
            Loyalty = null,
            Defense = null,
            Keywords = null,
            ColorIdentity = null,
            Legalities = null,
            Cmc = null,
            PayloadName = null,
            PayloadManaCost = null,
            PayloadTypeLine = "Artifact",
            CardFaces = [new CatalogCardFace { Name = "Relic", ManaCost = null, TypeLine = null, OracleText = null }],
        };

        var fromOmitted = CardSnapshotNormalizer.Normalize(omitted);
        var fromNulls = CardSnapshotNormalizer.Normalize(nulls);

        Assert.Equal(TestGames.Canonical(fromOmitted), TestGames.Canonical(fromNulls));
        Assert.Equal(
            TestGames.Canonical(CompiledTestCards.Compile(SupportTiers.Covered, omitted)),
            TestGames.Canonical(CompiledTestCards.Compile(SupportTiers.Covered, nulls)));
    }

    [Fact]
    public void KeepsAMissingTypeLineExplicit()
    {
        var snapshot = CardSnapshotNormalizer.Normalize(new CatalogCardFacts
        {
            OracleCardId = "relic",
            Name = "Unknown Relic",
            PayloadName = "Unknown Relic",
            ColorIdentity = ["G"],
        });

        Assert.Null(snapshot.TypeLine);
        Assert.Empty(snapshot.CardTypes);
        Assert.Null(snapshot.ManaValue);
        Assert.Equal(SupportStatus.Unsupported, snapshot.SupportStatus);
        Assert.Equal(["missing_type_line"], snapshot.UnsupportedReasons);
    }

    [Fact]
    public void KeepsUnknownBasicLandManaExplicit()
    {
        var facts = new CatalogCardFacts
        {
            OracleCardId = "lair",
            Name = "Lair",
            PayloadName = "Lair",
            PayloadTypeLine = "Basic Land — Lair",
            Cmc = 0,
            ColorIdentity = [],
        };
        var snapshot = CardSnapshotNormalizer.Normalize(facts);
        var bundle = CompiledTestCards.Compile(SupportTiers.Covered, facts);
        var capability = bundle.CardsByOracleId["lair"];

        Assert.True(snapshot.IsBasicLand);
        Assert.Empty(snapshot.ProducedManaColors);
        Assert.Equal(SupportStatus.Unsupported, snapshot.SupportStatus);
        Assert.Equal(["basic_land_mana_unknown"], snapshot.UnsupportedReasons);
        Assert.Equal(SupportStatus.Unsupported, capability.SupportStatus);
        Assert.Equal(["basic_land_mana_unknown"], capability.UnsupportedReasons);
        Assert.Contains("lair", bundle.UnsupportedCardIds);
    }
}
