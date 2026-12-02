using System.Text;
using System.Text.Json;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Catalog.Support;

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

    private static readonly string Directory =
        Path.Combine(IngestionTestSupport.RepositoryRoot(), "tests", "Fixtures", "catalog", "card-facts-agreement");

    [Fact]
    public void TheServerMapsEachFixturePrintToItsExpectedFacts()
    {
        var expected = ExpectedFacts();
        var rows = Rows();

        Assert.Equal(12, rows.Length);
        Assert.Equal(rows.Length, expected.Length);
        for (var index = 0; index < rows.Length; index++)
        {
            var facts = CatalogDeckCards.Facts(rows[index], legalitiesWithheld: false);

            Assert.Equal(JsonSerializer.Serialize(expected[index], Options), JsonSerializer.Serialize(facts, Options));
        }
    }

    /// <summary>
    /// Each fixture print, mapped through the server's facts path as Decks maps it, assesses
    /// <c>current</c> against a manifest whose rows are built from the expected facts the seed
    /// reader also checks, both with its stored legalities and with them withheld: the assessment
    /// never reads legalities.
    /// </summary>
    [Fact]
    public void EachFixturePrintAssessesCurrentWithStoredAndWithheldLegalities()
    {
        var manifest = TestSupportManifests.Over(ExpectedFacts().Select(DeckCatalogCardFactsMapping.ToCatalogCardFacts));
        var rows = Rows();

        Assert.Equal(12, manifest.Rows.Count);
        foreach (var withheld in new[] { false, true })
        {
            foreach (var row in rows)
            {
                var facts = DeckCatalogCardFactsMapping.ToCatalogCardFacts(CatalogDeckCards.Facts(row, legalitiesWithheld: withheld));
                Assert.Equal(withheld, facts.Legalities is null or { IsEmpty: true });

                var assessment = manifest.Assess(facts);

                Assert.True(
                    assessment.State == SupportAssessmentState.Current,
                    $"{facts.Name} (legalities withheld: {withheld}) assesses {assessment.State}.");
            }
        }
    }

    private static DeckCatalogCardFacts[] ExpectedFacts() =>
        JsonSerializer.Deserialize<DeckCatalogCardFacts[]>(File.ReadAllBytes(Path.Combine(Directory, "expected-facts.json")))!;

    /// <summary>Each fixture print as the stored row the server's facts path reads.</summary>
    private static CatalogDeckCards.CardRow[] Rows()
    {
        using var payloads = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Directory, "payloads.json")));
        return
        [
            .. payloads.RootElement.EnumerateArray().Select(static (print, index) =>
            {
                var raw = print.GetRawText();
                var payload = new ProviderPayload(print);
                var faceNames = CatalogPrintNormalizer.Normalize(payload, Encoding.UTF8.GetBytes(raw), CatalogResolvedSets.Empty, index).FaceNames;
                return new CatalogDeckCards.CardRow(
                    Guid.Parse(payload.GetString("oracle_id")!),
                    payload.GetString("name")!,
                    [.. faceNames],
                    raw,
                    null, null, null, null, null, null, null, null, null, null, null, null, null);
            })
        ];
    }
}
