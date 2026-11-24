using System.Reflection;
using Grimoire.GameRules.Snapshots;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// The in-memory parts of deck resolution: key normalization, the print choice among one
/// card's hint matches, candidate order, and the card facts a stored row maps to.
/// </summary>
public sealed class DeckImportKeysTests
{
    [Theory]
    [InlineData("Lightning Bolt", "lightning bolt")]
    [InlineData("  Lightning \t\n Bolt  ", "lightning bolt")]
    [InlineData("Fire / Ice", "fire // ice")]
    [InlineData("Fire // Ice", "fire // ice")]
    [InlineData("Fire  /  Ice", "fire // ice")]
    [InlineData("Fire//Ice", "fire//ice")]
    [InlineData("Fire /Ice", "fire /ice")]
    [InlineData("Fire /// Ice", "fire /// ice")]
    [InlineData("A / B // C", "a // b // c")]
    [InlineData("", "")]
    public void NamesNormalizeCaseWhitespaceAndSpacedSeparators(string name, string expected)
    {
        Assert.Equal(expected, DeckImportKeys.Name(name));
    }

    /// <summary>
    /// Every capital sigma lowercases to <c>σ</c>, with no final-sigma rule, as PostgreSQL
    /// <c>lower()</c> lowercases a stored name; a typed final <c>ς</c> stays as it is.
    /// </summary>
    [Theory]
    [InlineData("ΟΔΥΣΣΕΥΣ, Who Wandered", "οδυσσευσ, who wandered")]
    [InlineData("ΟΔΥΣΣΕΥΣ", "οδυσσευσ")]
    [InlineData("  ΟΔΥΣΣΕΥΣ  /  ΑΙΑΣ ", "οδυσσευσ // αιασ")]
    [InlineData("Οδυσσευς", "οδυσσευς")]
    public void NamesLowercaseEverySigmaWithoutTheFinalForm(string name, string expected)
    {
        Assert.Equal(expected, DeckImportKeys.Name(name));
    }

    [Theory]
    [InlineData(" sld ", "SLD")]
    [InlineData("Glm", "GLM")]
    public void SetCodesTrimAndUppercase(string setCode, string expected)
    {
        Assert.Equal(expected, DeckImportKeys.SetCode(setCode));
    }

    [Theory]
    [InlineData(" #12A ", "12a")]
    [InlineData("##7", "7")]
    [InlineData("1638★", "1638★")]
    public void CollectorNumbersTrimDropLeadingHashesAndLowercase(string collectorNumber, string expected)
    {
        Assert.Equal(expected, DeckImportKeys.CollectorNumber(collectorNumber));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  \t", false)]
    [InlineData("7", true)]
    public void AHintPartIsPresentWhenItIsNotBlank(string? value, bool present)
    {
        Assert.Equal(present, DeckImportKeys.IsPresent(value));
    }

    [Fact]
    public void ThePrintChoiceOrdersBySetCodeThenCollectorNumberThenId()
    {
        var oracle = new DeckCatalogOracleCard(Guid.Parse("d0000000-0000-4000-8000-000000000031"), "Hollow Lantern");
        var names = new HashSet<string>(StringComparer.Ordinal) { "hollow lantern" };
        var key = new CatalogImportResolver.HintKey("GLM", "12a");
        CatalogImportResolver.HintPrint Print(string id, string setCode, string collectorNumber) =>
            new(key, Guid.Parse(id), oracle, setCode, collectorNumber, IsSpecial: false, names);

        var lowerSet = Print("d0000000-0000-4000-8000-000000001031", "glm", "12a");
        var lowerNumber = Print("d0000000-0000-4000-8000-000000001032", "GLM", "12a");
        var upperNumber = Print("d0000000-0000-4000-8000-000000001033", "GLM", "12A");
        var lowerId = Print("d0000000-0000-4000-8000-000000001000", "GLM", "12A");

        Assert.Equal(upperNumber, CatalogImportResolver.ChoosePrint([lowerSet, lowerNumber, upperNumber]));
        Assert.Equal(lowerId, CatalogImportResolver.ChoosePrint([upperNumber, lowerId, lowerSet]));
    }

    [Fact]
    public void CandidatesAreDistinctAndOrderedByNameThenId()
    {
        var gloam = new DeckCatalogOracleCard(Guid.Parse("d0000000-0000-4000-8000-000000000011"), "Gloam // Glimmer");
        var glimmer = new DeckCatalogOracleCard(Guid.Parse("d0000000-0000-4000-8000-000000000012"), "Glimmer");
        var high = new DeckCatalogOracleCard(Guid.Parse("80000000-0000-4000-8000-000000000002"), "Mirror Warden");
        var low = new DeckCatalogOracleCard(Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe"), "Mirror Warden");

        Assert.Equal([glimmer, gloam], CatalogImportResolver.Distinct([gloam, glimmer, gloam]));
        Assert.Equal([low, high], CatalogImportResolver.Distinct([high, low, high]));
    }

    [Fact]
    public void EveryFactIsReadFromAStoredRow()
    {
        var row = CardRow(
            """
            {
              "name": "Ayara // Ayara Ascended", "layout": "transform", "oracle_text": "Front text",
              "power": "2", "toughness": "3", "loyalty": "4", "defense": "5",
              "keywords": ["Flying"], "color_identity": ["B", "R"],
              "legalities": {"vintage": "legal", "commander": "banned"},
              "cmc": 3.5, "mana_cost": "{1}{B}{R}", "type_line": "Legendary Creature",
              "card_faces": [
                {"name": "Ayara", "mana_cost": "{1}{B}", "type_line": "Creature", "oracle_text": "Front"},
                {"name": "Ayara Ascended"}
              ]
            }
            """);

        var facts = CatalogDeckCards.Facts(row, legalitiesWithheld: false);

        foreach (var property in typeof(DeckCatalogCardFacts).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            Assert.True(property.GetValue(facts) is not null, $"{property.Name} was not read.");
        }

        Assert.Equal("0000aaaa-0000-4000-8000-000000000001", facts.OracleCardId);
        Assert.Equal("Ayara // Ayara Ascended", facts.Name);
        Assert.Equal(["Ayara", "Ayara Ascended"], facts.FaceNames!.Value);
        Assert.Equal("transform", facts.Layout);
        Assert.Equal("Front text", facts.OracleText);
        Assert.Equal(("2", "3", "4", "5"), (facts.Power, facts.Toughness, facts.Loyalty, facts.Defense));
        Assert.Equal(["Flying"], facts.Keywords!.Value);
        Assert.Equal(["B", "R"], facts.ColorIdentity!.Value);
        Assert.Equal(["commander", "vintage"], facts.Legalities!.Keys);
        Assert.Equal("banned", facts.Legalities["commander"]);
        Assert.Equal(3.5m, facts.Cmc);
        Assert.Equal(("Ayara // Ayara Ascended", "{1}{B}{R}", "Legendary Creature"), (facts.PayloadName, facts.PayloadManaCost, facts.PayloadTypeLine));
        Assert.Equal(
            [
                new DeckCatalogCardFace { Name = "Ayara", ManaCost = "{1}{B}", TypeLine = "Creature", OracleText = "Front" },
                new DeckCatalogCardFace { Name = "Ayara Ascended" },
            ],
            facts.CardFaces!.Value);
    }

    [Fact]
    public void WithheldLegalitiesAreAnEmptyMapAndOtherFactsStand()
    {
        var facts = CatalogDeckCards.Facts(
            CardRow("""{"legalities": {"standard": "not_legal"}, "oracle_text": "Flying"}"""),
            legalitiesWithheld: true);

        Assert.Empty(facts.Legalities!);
        Assert.Equal("Flying", facts.OracleText);
    }

    [Fact]
    public void MissingOrMistypedPayloadFieldsReadAsNull()
    {
        var facts = CatalogDeckCards.Facts(
            CardRow("""{"keywords": "Flying", "legalities": [], "cmc": "3", "card_faces": {}, "power": 2}"""),
            legalitiesWithheld: false);

        Assert.Null(facts.Keywords);

        // A missing color identity is colorless, not unavailable.
        Assert.Empty(facts.ColorIdentity!.Value);
        Assert.Null(facts.Legalities);
        Assert.Null(facts.Cmc);
        Assert.Null(facts.CardFaces);
        Assert.Null(facts.Power);
        Assert.Null(facts.Layout);
    }

    [Fact]
    public void TheDeckCardFactsMirrorTheGameRulesCardFacts()
    {
        Assert.Equal(Members(typeof(CatalogCardFacts), typeof(CatalogCardFace)), Members(typeof(DeckCatalogCardFacts), typeof(DeckCatalogCardFace)));
        Assert.Equal(Members(typeof(CatalogCardFace), typeof(CatalogCardFace)), Members(typeof(DeckCatalogCardFace), typeof(DeckCatalogCardFace)));
    }

    private static string[] Members(Type type, Type faceType)
    {
        return
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Select(property => $"{property.Name}:{TypeName(property.PropertyType, faceType)}")
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string TypeName(Type type, Type faceType)
    {
        if (type == faceType)
        {
            return "Face";
        }

        return type.IsGenericType
            ? $"{type.GetGenericTypeDefinition().Name}<{string.Join(',', type.GetGenericArguments().Select(argument => TypeName(argument, faceType)))}>"
            : type.Name;
    }

    private static CatalogDeckCards.CardRow CardRow(string payload)
    {
        return new CatalogDeckCards.CardRow(
            Guid.Parse("0000aaaa-0000-4000-8000-000000000001"),
            "Ayara // Ayara Ascended",
            ["Ayara", "Ayara Ascended"],
            payload,
            FeaturedId: null,
            FeaturedSetCode: null,
            FeaturedSetName: null,
            FeaturedCollectorNumber: null,
            FeaturedRarity: null,
            FeaturedIconSvgUri: null,
            FeaturedImageUri: null,
            FeaturedPriceUsd: null,
            CandidateReleasedAt: null,
            CandidateLayout: null,
            CandidateSetType: null,
            CandidateSetName: null,
            CandidatePayload: null);
    }
}
