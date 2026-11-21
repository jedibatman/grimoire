using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Pricing;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog.Pricing;

/// <summary>
/// The pricing refresh reads a source element exactly as the import does: prices and finish
/// flags agree with <see cref="CatalogPrintNormalizer"/> for every shape, and only an object
/// with a string <c>id</c> is priced.
/// </summary>
public sealed class CatalogPricingPayloadTests
{
    private const string Id = "6f1b2c3d-0000-4000-8000-000000000001";

    public static TheoryData<string> PriceShapes => new()
    {
        """{"usd":"1.50","usd_foil":null,"usd_etched":"","eur":"0.9","eur_foil":"10","tix":"0.01"}""",
        """{"usd":1.5,"usd_foil":2,"eur":1e2,"tix":0.10}""",
        """{"usd":"1.500","eur_foil":12.0}""",
        """{}"""
    };

    public static TheoryData<string?, string> FinishShapes => new()
    {
        { """["nonfoil","foil"]""", """{"etched":true}""" },
        { null, """{"nonfoil":true,"foil":false,"etched":"yes"}""" },
        { """["etched"]""", "{}" },
        { "\"foil\"", """{"foil":true}""" }
    };

    [Theory]
    [MemberData(nameof(PriceShapes))]
    public async Task PricesMatchTheImportNormalizer(string prices)
    {
        var card = Card(new JsonObject { ["prices"] = JsonNode.Parse(prices) });

        var (imported, inputs) = await ReadBothAsync(card);

        Assert.Equal(
            (imported.PriceUsd, imported.PriceUsdFoil, imported.PriceUsdEtched, imported.PriceEur, imported.PriceEurFoil, imported.PriceTix),
            (inputs.PriceUsd, inputs.PriceUsdFoil, inputs.PriceUsdEtched, inputs.PriceEur, inputs.PriceEurFoil, inputs.PriceTix));
        Assert.Equal(
            new[] { imported.PriceUsd, imported.PriceUsdFoil, imported.PriceUsdEtched, imported.PriceEur, imported.PriceEurFoil, imported.PriceTix }
                .Select(static price => price?.Scale),
            new[] { inputs.PriceUsd, inputs.PriceUsdFoil, inputs.PriceUsdEtched, inputs.PriceEur, inputs.PriceEurFoil, inputs.PriceTix }
                .Select(static price => price?.Scale));
    }

    [Theory]
    [MemberData(nameof(FinishShapes))]
    public async Task FinishFlagsMatchTheImportNormalizer(string? finishes, string legacy)
    {
        var extra = JsonNode.Parse(legacy)!.AsObject();
        if (finishes is not null)
        {
            extra["finishes"] = JsonNode.Parse(finishes);
        }

        var (imported, inputs) = await ReadBothAsync(Card(extra));

        Assert.Equal(
            (imported.IsNonfoilAvailable, imported.IsFoilAvailable, imported.IsEtchedAvailable),
            (inputs.IsNonfoilAvailable, inputs.IsFoilAvailable, inputs.IsEtchedAvailable));
    }

    [Fact]
    public void PatchCarriesOnlyThePresentMergedKeys()
    {
        var card = Card(new JsonObject
        {
            ["prices"] = new JsonObject { ["usd"] = "1.00" },
            ["foil"] = null,
            ["artist"] = "Not Merged"
        });

        var inputs = CatalogPricingPayload.Read(Element(card), 0);

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""{"prices":{"usd":"1.00"},"foil":null}"""),
            JsonNode.Parse(inputs.PayloadPatch)));
        Assert.Equal(["prices", "finishes", "nonfoil", "foil", "etched"], CatalogPricingPayload.MergedPayloadKeys);
    }

    [Fact]
    public void OnlyAnObjectWithAStringIdIsPriced()
    {
        Assert.Equal(Guid.Parse(Id), CatalogPricingPayload.SourceId(Element(Card(new JsonObject())), 0));
        Assert.Null(CatalogPricingPayload.SourceId(Element(new JsonObject { ["id"] = 7 }), 0));
        Assert.Null(CatalogPricingPayload.SourceId(Element(new JsonObject()), 0));
        Assert.Null(CatalogPricingPayload.SourceId(JsonElement.Parse("[1]"), 0));
        Assert.Throws<CatalogSourceFormatException>(() =>
            CatalogPricingPayload.SourceId(Element(new JsonObject { ["id"] = "not-a-uuid" }), 3));
    }

    [Fact]
    public void APricesValueThatIsNotAnObjectIsAFormatError()
    {
        Assert.Throws<CatalogSourceFormatException>(() =>
            CatalogPricingPayload.Read(Element(Card(new JsonObject { ["prices"] = "1.00" })), 0));
        Assert.Throws<CatalogSourceFormatException>(() =>
            CatalogPricingPayload.Read(Element(Card(new JsonObject { ["prices"] = new JsonObject { ["usd"] = "abc" } })), 0));
    }

    private static JsonObject Card(JsonObject extra)
    {
        var card = IngestionTestSupport.Card(Id, "6f1b2c3d-0000-4000-8000-0000000000ff", set: "tst");
        foreach (var (key, value) in extra)
        {
            card[key] = value?.DeepClone();
        }

        return card;
    }

    private static JsonElement Element(JsonNode node) => JsonElement.Parse(node.ToJsonString());

    private static async Task<(NormalizedCatalogPrint Imported, CatalogPricingInputs Inputs)> ReadBothAsync(JsonObject card)
    {
        var (_, rows) = await IngestionTestSupport.StreamAsync(
            IngestionTestSupport.JsonArray([card]),
            IngestionTestSupport.Sets(IngestionTestSupport.Set("tst")));
        var imported = Assert.Single(rows);
        var inputs = CatalogPricingPayload.Read(Element(card), 0);
        Assert.False(imported.Payload.IsEmpty);
        return (imported, inputs);
    }
}
