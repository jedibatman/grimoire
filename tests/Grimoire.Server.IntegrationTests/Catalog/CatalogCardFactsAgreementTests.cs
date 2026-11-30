using System.Text;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The server side of the card-facts agreement: the shared fixture's print payloads, taken
/// unchanged from the committed seed, map through the server's stored-payload facts to the
/// expected facts. The rules tests' seed reader maps the same payloads and checks the same file,
/// so neither side can drift without a test failing. No database.
/// </summary>
public sealed class CatalogCardFactsAgreementTests
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    [Fact]
    public void TheServerMapsEachFixturePrintToItsExpectedFacts()
    {
        var directory = Path.Combine(IngestionTestSupport.RepositoryRoot(), "tests", "Fixtures", "catalog", "card-facts-agreement");
        using var payloads = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, "payloads.json")));
        var expected = JsonSerializer.Deserialize<DeckCatalogCardFacts[]>(File.ReadAllBytes(Path.Combine(directory, "expected-facts.json")))!;
        var prints = payloads.RootElement.EnumerateArray().ToArray();

        Assert.Equal(12, prints.Length);
        Assert.Equal(prints.Length, expected.Length);
        for (var index = 0; index < prints.Length; index++)
        {
            var raw = prints[index].GetRawText();
            var payload = new ProviderPayload(prints[index]);
            var faceNames = CatalogPrintNormalizer.Normalize(payload, Encoding.UTF8.GetBytes(raw), CatalogResolvedSets.Empty, index).FaceNames;
            var row = new CatalogDeckCards.CardRow(
                Guid.Parse(payload.GetString("oracle_id")!),
                payload.GetString("name")!,
                [.. faceNames],
                raw,
                null, null, null, null, null, null, null, null, null, null, null, null, null);

            var facts = CatalogDeckCards.Facts(row, legalitiesWithheld: false);

            Assert.Equal(JsonSerializer.Serialize(expected[index], Options), JsonSerializer.Serialize(facts, Options));
        }
    }
}
