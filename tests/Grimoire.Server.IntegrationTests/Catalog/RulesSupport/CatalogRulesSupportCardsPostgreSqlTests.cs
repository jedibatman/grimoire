using System.Data;
using System.Text.Json;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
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

    /// <summary>
    /// A test-local copy of the replaced read's identifier query (speed-up-mechanic-glossary
    /// design Decision 4): the cards legal or restricted in at least one format, by identifier.
    /// </summary>
    private const string ReplacedOrderedIdsSql = """
        SELECT c.id
        FROM public.catalog_oracle_cards AS c
        WHERE c.game = 'mtg'
          AND c.provider = 'scryfall'
          AND EXISTS (
              SELECT 1
              FROM unnest(@formats) AS f(format)
              WHERE c.payload -> 'legalities' ->> f.format = ANY(@legal_statuses))
        ORDER BY c.id
        """;

    /// <summary>A test-local copy of the replaced read's batch query.</summary>
    private const string ReplacedBatchSql = """
        SELECT c.id, c.name, c.face_names, c.payload::text
        FROM public.catalog_oracle_cards AS c
        WHERE c.id = ANY(@oracle_card_ids)
          AND c.game = 'mtg'
          AND c.provider = 'scryfall'
        """;

    /// <summary>The replaced identifier query's legality test, on one payload.</summary>
    private const string ReplacedLegalitySql = """
        SELECT EXISTS (
            SELECT 1
            FROM unnest(@formats) AS f(format)
            WHERE @payload::jsonb -> 'legalities' ->> f.format = ANY(@legal_statuses))
        """;

    private static readonly string[] FormatKeys = [.. LegalityProductRule.Formats.Select(static format => format.Key)];

    /// <summary>
    /// Legality maps at the edges of the rule, by what each one holds, and whether the card is kept. Formats outside the
    /// thirteen (<c>future</c>, <c>gladiator</c>, <c>premodern</c>) never count.
    /// </summary>
    public static TheoryData<string, string, bool> LegalityCases => new()
    {
        { "legal in one format", """{"legalities":{"modern":"legal","vintage":"not_legal"}}""", true },
        { "restricted only", """{"legalities":{"vintage":"restricted","commander":"banned"}}""", true },
        { "banned everywhere", """{"legalities":{"standard":"banned","modern":"banned","vintage":"banned","commander":"banned"}}""", false },
        { "not legal everywhere", """{"legalities":{"standard":"not_legal","commander":"not_legal"}}""", false },
        { "legal only in formats outside the thirteen", """{"legalities":{"future":"legal","gladiator":"legal","premodern":"legal"}}""", false },
        { "a format omitted, legal in another", """{"legalities":{"pauper":"legal"}}""", true },
        { "an empty map", """{"legalities":{}}""", false },
        { "no map", """{}""", false },
        { "a map that is not an object", """{"legalities":["legal"]}""", false },
        { "a status that is not a string", """{"legalities":{"modern":true,"vintage":null}}""", false },
        { "a status in another case", """{"legalities":{"modern":"Legal"}}""", false },
    };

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

    /// <summary>
    /// The keyset read hands the sink the same cards, in the same order, with the same facts as
    /// the replaced identifier-list read, at batch sizes that split the fixture at many points.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(CatalogRulesSupportCards.DefaultBatchSize)]
    public async Task TheKeysetReadStreamsTheSameCardsOrderAndFactsAsTheReplacedRead(int batchSize)
    {
        await using var host = await CreateAsync(fixture);
        await using var services = await ServerServices.CreateGuardedAsync(fixture.ServerSettings(), Cancellation);
        var source = new CatalogRulesSupportCards(
            services.GetRequiredService<IDbContextFactory<CatalogDbContext>>(),
            services.GetRequiredService<ICatalogReadiness>(),
            services.GetRequiredService<ICatalogReadinessInvalidation>(),
            batchSize);
        var sink = new RecordingSink();

        var read = await source.ReadAsync(sink, Cancellation);

        var expected = await ReplacedReadAsync();
        Assert.Equal(expected.Count, Assert.IsType<RulesSupportCardsRead.Completed>(read).Cards);
        Assert.Equal(expected.Select(static card => card.OracleCardId), sink.Cards.Select(static card => card.OracleCardId));
        Assert.Equal(expected.Select(Fingerprint), sink.Cards.Select(Fingerprint));
        Assert.DoesNotContain(sink.Cards, static card => card.OracleCardId == NewmoonHerald);
        Assert.Contains(sink.Cards, static card => card.OracleCardId == BlackLotus);
    }

    /// <summary>
    /// <see cref="CatalogRulesSupportCards.IsLegalAnywhere"/> keeps exactly the cards the replaced
    /// SQL kept and the snapshot builder keeps, at every edge of the legality rule.
    /// </summary>
    [Theory]
    [MemberData(nameof(LegalityCases))]
    public async Task TheLegalityTestAgreesWithTheReplacedSqlAndTheSnapshot(string description, string payload, bool kept)
    {
        var facts = CatalogDeckCards.Facts(Row(Guid.Parse("00000000-0000-4000-8000-0000000000e1"), "Edge Relic", payload), legalitiesWithheld: false);

        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(ReplacedLegalitySql, connection);
        command.Parameters.Add(TextArray("formats", FormatKeys));
        command.Parameters.Add(TextArray("legal_statuses", ["legal", "restricted"]));
        command.Parameters.Add(new NpgsqlParameter("payload", NpgsqlDbType.Text) { Value = payload });
        var replacedKeeps = (bool)(await command.ExecuteScalarAsync(Cancellation))!;

        var manifest = SupportManifest.Parse(File.ReadLines(RulesSupportSeed.ManifestPath)).Manifest;
        var builder = new RulesSupportSnapshotBuilder(manifest, CapabilityTaxonomy.Embedded);
        builder.Begin(null, null);
        builder.Add(facts);
        var snapshotKeeps = builder.Build().CardCount == 1;

        Assert.True(kept == CatalogRulesSupportCards.IsLegalAnywhere(facts), description);
        Assert.True(kept == replacedKeeps, description);
        Assert.True(kept == snapshotKeeps, description);
    }

    /// <summary>The replaced read, from test-local copies of its two queries, in one repeatable-read transaction.</summary>
    private async Task<List<DeckCatalogCardFacts>> ReplacedReadAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, Cancellation);

        var ids = new List<Guid>();
        await using (var command = new NpgsqlCommand(ReplacedOrderedIdsSql, connection, transaction))
        {
            command.Parameters.Add(TextArray("formats", FormatKeys));
            command.Parameters.Add(TextArray("legal_statuses", ["legal", "restricted"]));
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        var rows = new Dictionary<Guid, CatalogDeckCards.CardRow>();
        await using (var command = new NpgsqlCommand(ReplacedBatchSql, connection, transaction))
        {
            command.Parameters.Add(new NpgsqlParameter("oracle_card_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = ids.ToArray() });
            await using var reader = await command.ExecuteReaderAsync(Cancellation);
            while (await reader.ReadAsync(Cancellation))
            {
                var row = Row(reader.GetGuid(0), reader.GetString(1), reader.GetString(3)) with { FaceNames = reader.GetFieldValue<string[]>(2) };
                rows.Add(row.Id, row);
            }
        }

        Assert.NotEmpty(ids);
        return [.. ids.Select(id => CatalogDeckCards.Facts(rows[id], legalitiesWithheld: false))];
    }

    private static CatalogDeckCards.CardRow Row(Guid id, string name, string payload)
    {
        return new CatalogDeckCards.CardRow(id, name, [], payload, null, null, null, null, null, null, null, null, null, null, null, null, null);
    }

    /// <summary>Every fact the snapshot reads, as JSON, so two reads compare by value.</summary>
    private static string Fingerprint(DeckCatalogCardFacts facts) => JsonSerializer.Serialize(facts);

    private static NpgsqlParameter TextArray(string name, string[] values)
    {
        return new NpgsqlParameter(name, NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = values };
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
