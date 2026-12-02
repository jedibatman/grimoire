using System.Text;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Internal.Validation;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Support;

/// <summary>The browser fixture manifest agreement test's own PostgreSQL collection.</summary>
[CollectionDefinition(Name)]
public sealed class BrowserFixtureManifestPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "browser-fixture-manifest-postgresql";
}

/// <summary>
/// The database side of the browser playtest fixture manifest
/// (<c>tests/Fixtures/playtest/e2e-seed/rules_support_manifest.jsonl</c>): the rules tests build it
/// from the SQL text of the three catalog fixture files with no database, and this test loads the
/// same files in the harness's order and checks that the Catalog read contract serves the same
/// Oracle cards, each assessing <c>current</c> against it.
/// </summary>
[Collection(BrowserFixtureManifestPostgreSqlTestGroup.Name)]
public sealed class BrowserFixtureManifestAgreementTests(PostgreSqlFixture fixture)
{
    [Fact]
    public async Task TheBrowserPlaytestCatalogServesTheManifestsCardsAndEachAssessesCurrent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var parse = SupportManifest.Parse(File.ReadLines(PostgreSqlFixture.FixturePath("playtest", "e2e-seed", "rules_support_manifest.jsonl")));
        Assert.Equal(SupportManifestAvailability.Available, parse.Availability);
        var manifest = parse.Manifest;

        await fixture.ResetWithCatalogDataAsync(cancellationToken);
        foreach (var supplement in new[] { PostgreSqlFixture.FixturePath("decks", "deck-catalog.supplement.sql"), PostgreSqlFixture.FixturePath("playtest", "playtest-decks.supplement.sql") })
        {
            await fixture.ExecuteMigratorAsync(await File.ReadAllTextAsync(supplement, Encoding.UTF8, cancellationToken), cancellationToken);
        }

        var ids = await OracleCardIdsAsync(cancellationToken);
        Assert.Equal(manifest.Rows.Keys, ids.Select(static id => id.ToString()).Order(StringComparer.Ordinal));

        await using var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), cancellationToken);
        var result = await services.GetRequiredService<ICatalogDeckCards>().GetAsync(ids, [], cancellationToken);
        var cards = Assert.IsType<DeckCatalogCardsResult.Available>(result).Cards.Values;
        Assert.Equal(ids.Count, cards.Count());
        Assert.All(cards, card =>
        {
            var facts = DeckCatalogCardFactsMapping.ToCatalogCardFacts(card.Facts);
            var assessment = manifest.Assess(facts);
            Assert.True(assessment.State == SupportAssessmentState.Current, $"{facts.Name} ({facts.OracleCardId}) assesses {assessment.State}.");
        });
    }

    /// <summary>Every <c>mtg</c> Scryfall Oracle card in the fixture database's catalog.</summary>
    private async Task<IReadOnlyList<Guid>> OracleCardIdsAsync(CancellationToken cancellationToken)
    {
        var ids = new List<Guid>();
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT id FROM public.catalog_oracle_cards WHERE game = 'mtg' AND provider = 'scryfall'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            ids.Add(reader.GetGuid(0));
        }

        return ids;
    }
}
