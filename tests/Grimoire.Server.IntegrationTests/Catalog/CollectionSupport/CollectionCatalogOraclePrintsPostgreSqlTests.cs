using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal;
using Grimoire.Server.Features.Catalog.Internal.Composition;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Catalog.Ingestion;
using Grimoire.Server.IntegrationTests.Collection;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.CollectionSupport;

/// <summary>
/// The catalog contract the collection's owned count route reads, against PostgreSQL 16:
/// every print of each requested Oracle card and nothing else, nothing for an unknown
/// identifier, one query for 50 identifiers, and none for an empty request; and its
/// registration, found by the Catalog support discovery with no line in the module.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionCatalogOraclePrintsPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid OracleA = Guid.Parse("0a000000-0000-4000-8000-00000000000a");
    private static readonly Guid OracleB = Guid.Parse("0b000000-0000-4000-8000-00000000000b");
    private static readonly Guid OracleC = Guid.Parse("0c000000-0000-4000-8000-00000000000c");
    private static readonly Guid PrintA1 = Guid.Parse("a1000000-0000-4000-8000-000000000001");
    private static readonly Guid PrintA2 = Guid.Parse("a2000000-0000-4000-8000-000000000002");
    private static readonly Guid PrintB1 = Guid.Parse("b1000000-0000-4000-8000-000000000001");
    private static readonly Guid PrintC1 = Guid.Parse("c1000000-0000-4000-8000-000000000001");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TwoOracleCardsAnswerAllTheirPrintsAndNothingElse()
    {
        await using var catalog = await SeededAsync();

        var prints = await Prints(catalog).GetPrintOracleCardsAsync([OracleA, OracleB], Cancellation);

        Assert.Equal(
            [(PrintA1, OracleA), (PrintA2, OracleA), (PrintB1, OracleB)],
            prints.OrderBy(static entry => entry.Key).Select(static entry => (entry.Key, entry.Value)));
    }

    [Fact]
    public async Task AnUnknownIdentifierContributesNothing()
    {
        await using var catalog = await SeededAsync();
        var unknown = Guid.Parse("0f000000-0000-4000-8000-00000000000f");

        var alone = await Prints(catalog).GetPrintOracleCardsAsync([unknown], Cancellation);
        var beside = await Prints(catalog).GetPrintOracleCardsAsync([unknown, OracleC, unknown], Cancellation);

        Assert.Empty(alone);
        Assert.Equal([(PrintC1, OracleC)], beside.Select(static entry => (entry.Key, entry.Value)));
    }

    [Fact]
    public async Task FiftyIdentifiersIssueOneQueryAndNoneIssueNone()
    {
        await using var catalog = await SeededAsync();
        var prints = Prints(catalog);
        Guid[] requested = [OracleA, OracleB, .. Enumerable.Range(0, 48).Select(static _ => Guid.NewGuid())];
        await prints.GetPrintOracleCardsAsync([OracleA], Cancellation);

        IReadOnlyDictionary<Guid, Guid> answer;
        using (var counter = new NpgsqlCommandCounter())
        {
            answer = await prints.GetPrintOracleCardsAsync(requested, Cancellation);
            Assert.Equal(1, counter.Count);
        }

        using (var counter = new NpgsqlCommandCounter())
        {
            Assert.Empty(await prints.GetPrintOracleCardsAsync([], Cancellation));
            Assert.Equal(0, counter.Count);
        }

        Assert.Equal([PrintA1, PrintA2, PrintB1], answer.Keys.Order());
    }

    [Fact]
    public void TheRegistrationIsFoundByTheSupportDiscovery()
    {
        var discovered = CatalogSupportRegistrations
            .Discover(typeof(CatalogModule).Assembly)
            .Select(static registration => registration.GetType().FullName)
            .ToArray();
        var composed = new ServiceCollection();
        new CatalogModule().AddServices(composed);

        Assert.Contains("Grimoire.Server.Features.Catalog.Internal.CollectionSupport.CollectionSupportRegistration", discovered);
        Assert.Single(composed, static descriptor => descriptor.ServiceType == typeof(ICollectionCatalogOraclePrints));
    }

    private static ICollectionCatalogOraclePrints Prints(CatalogImportDatabase catalog) =>
        catalog.Services.GetRequiredService<ICollectionCatalogOraclePrints>();

    /// <summary>A catalog of three Oracle cards: A with two prints, B and C with one each.</summary>
    private async Task<CatalogImportDatabase> SeededAsync()
    {
        var catalog = await CatalogImportDatabase.CreateAsync(fixture, Cancellation);
        try
        {
            catalog.WriteSeedBundle(
                JsonArray(
                [
                    Card(PrintA1.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "161"),
                    Card(PrintA2.ToString(), OracleA.ToString(), "Lightning Bolt", "ldg", "162"),
                    Card(PrintB1.ToString(), OracleB.ToString(), "Counterspell", "ldg", "55"),
                    Card(PrintC1.ToString(), OracleC.ToString(), "Giant Growth", "ldg", "80")
                ]),
                CollectionTestDatabase.SetsBody());
            await catalog.SeedAsync(Cancellation);
            return catalog;
        }
        catch
        {
            await catalog.DisposeAsync();
            throw;
        }
    }
}
