using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The format snapshot's facts stream and its first build on the deck catalog fixture
/// (report-engine-coverage design Decision 5): one transaction reads the decisive completed
/// import, then exactly the cards legal or restricted in at least one of the thirteen formats.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogRulesSupportCardsPostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>Legal nowhere: <c>not_legal</c> in every format its payload names.</summary>
    private const string NewmoonHerald = "d0000000-0000-4000-8000-000000000041";

    /// <summary>Restricted in Vintage and banned or not legal everywhere else.</summary>
    private const string BlackLotus = "5089ec1a-f881-4d55-af14-5d996171203b";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TheStreamReadsTheDecisiveImportThenEveryCardLegalInAFormatAndNoOther()
    {
        await using var host = await CreateAsync(fixture);
        await using var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);
        var sink = new RecordingSink();

        var read = await services.GetRequiredService<IRulesSupportCardSource>().ReadAsync(sink, Cancellation);

        Assert.Equal(DecisiveImportId, sink.Import!.Id);
        var expected = await LegalSomewhereAsync();
        Assert.Equal(expected.Order(StringComparer.Ordinal), sink.Cards.Select(static card => card.OracleCardId).Order(StringComparer.Ordinal));
        Assert.Equal(sink.Cards.Count, Assert.IsType<RulesSupportCardsRead.Completed>(read).Cards);
        Assert.DoesNotContain(sink.Cards, static card => card.OracleCardId == NewmoonHerald);
        var lotus = Assert.Single(sink.Cards, static card => card.OracleCardId == BlackLotus);
        Assert.Equal("restricted", lotus.Legalities!["vintage"]);
    }

    [Fact]
    public async Task TheObservationReadsTheDecisiveImportInItsCompletionOrder()
    {
        await using var host = await CreateAsync(fixture);
        await using var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);
        var sink = new RecordingSink();
        var source = services.GetRequiredService<IRulesSupportCardSource>();

        var observed = Assert.IsType<RulesSupportObservation.Observed>(await source.ObserveAsync(Cancellation));
        await source.ReadAsync(sink, Cancellation);

        Assert.Equal(CatalogState.Available, observed.State);
        Assert.Equal(sink.Import, observed.Import);
    }

    /// <summary>
    /// A first read builds the snapshot over the fixture with the walk manifest: keyed by the
    /// decisive import, dated by its source time, and holding a card legal only through
    /// <c>restricted</c> as a not-assessed Vintage card that is not Commander-legal.
    /// </summary>
    [Fact]
    public async Task AFirstReadBuildsTheSnapshotOfTheDecisiveImport()
    {
        await using var host = await CreateAsync(fixture);
        await host.SetCatalogDataTimeAsync(new DateTime(2026, 11, 20, 23, 30, 0, DateTimeKind.Utc));
        try
        {
            await using var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);

            var read = await services.GetRequiredService<IRulesSupportReads>().GetAsync(Cancellation);

            var snapshot = Assert.IsType<RulesSupportRead.Ready>(read).Snapshot;
            Assert.Equal(DecisiveImportId, snapshot.Import!.Id);
            Assert.Equal(new DateTimeOffset(2026, 11, 20, 23, 30, 0, TimeSpan.Zero), snapshot.CatalogDataAsOf);
            Assert.Equal((await LegalSomewhereAsync()).Count, snapshot.CardCount);
            Assert.DoesNotContain(NewmoonHerald, snapshot.Cards.Keys);
            var lotus = snapshot.Cards[BlackLotus];
            Assert.Equal(["vintage"], lotus.LegalFormats);
            Assert.Equal(("not_assessed", "not_commander_legal"), (lotus.Assessment, lotus.NotAssessedReason));
            Assert.Contains(lotus, snapshot.Format("vintage")!.List(RulesSupportListStatuses.NotAssessed));
            Assert.DoesNotContain(lotus, snapshot.Format("commander")!.List(RulesSupportListStatuses.NotAssessed));
            Assert.Same(snapshot, Assert.IsType<RulesSupportRead.Ready>(await services.GetRequiredService<IRulesSupportReads>().GetAsync(Cancellation)).Snapshot);
        }
        finally
        {
            await host.SetCatalogDataTimeAsync(null);
        }
    }

    /// <summary>Every stored MTG Oracle card legal or restricted in one of the thirteen formats, decided here from the raw payload.</summary>
    private async Task<List<string>> LegalSomewhereAsync()
    {
        var formats = LegalityProductRule.Formats.Select(static format => format.Key).ToHashSet(StringComparer.Ordinal);
        var legal = new List<string>();
        var nowhere = 0;
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT id, COALESCE(payload -> 'legalities', '{}'::jsonb)::text FROM public.catalog_oracle_cards WHERE game = 'mtg' AND provider = 'scryfall'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        while (await reader.ReadAsync(Cancellation))
        {
            using var legalities = JsonDocument.Parse(reader.GetString(1));
            var isLegal = legalities.RootElement.ValueKind == JsonValueKind.Object &&
                legalities.RootElement.EnumerateObject().Any(property =>
                    formats.Contains(property.Name) &&
                    property.Value.ValueKind == JsonValueKind.String &&
                    property.Value.GetString() is "legal" or "restricted");
            if (isLegal)
            {
                legal.Add(reader.GetGuid(0).ToString());
            }
            else
            {
                nowhere++;
            }
        }

        Assert.NotEqual(0, nowhere);
        return legal;
    }

    private sealed class RecordingSink : IRulesSupportCardSink
    {
        public RulesSupportImport? Import { get; private set; }

        public List<DeckCatalogCardFacts> Cards { get; } = [];

        public void Begin(RulesSupportImport? import, DateTimeOffset? catalogDataAsOf)
        {
            Assert.Empty(Cards);
            Import = import;
        }

        public void Add(DeckCatalogCardFacts facts) => Cards.Add(facts);
    }
}
