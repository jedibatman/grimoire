using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Catalog.DeckSupport;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.PlaytestSupport;

/// <summary>
/// The Commander-legal card stream on the catalog fixture plus the deck supplement: selection
/// by stored Commander legality over Magic Scryfall cards only, case-folded name then
/// identifier order, facts equal to the deck card reader's apart from withholding, batches in
/// one read-only repeatable-read transaction, and the states that refuse it.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogCommanderLegalCardsPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly Guid Atraxa = Guid.Parse("7e6b9b59-cd68-4e3c-827b-38833c92d6eb");
    private static readonly Guid NewmoonHerald = Guid.Parse("d0000000-0000-4000-8000-000000000041");
    private static readonly Guid Forest = Guid.Parse("b34bb2dc-c1af-4d77-b0b3-a0fb342a5fc6");
    private static readonly Guid MirrorWardenLow = Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe");
    private static readonly Guid MirrorWardenHigh = Guid.Parse("80000000-0000-4000-8000-000000000002");
    private static readonly Guid CrossSourceSentinel = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly DateTime AtraxaFirstRelease = new(2016, 11, 11, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task EveryStoredCommanderLegalMagicScryfallCardIsVisitedOnceInNameThenIdentifierOrder()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        // The expected stream, computed here from the stored rows: Magic Scryfall cards whose
        // stored Commander legality is legal, by the case-folded name in binary order, then id.
        var expected = (await host.StoredOracleCardsAsync())
            .Where(static card => card is { Game: "mtg", Provider: "scryfall" })
            .Where(static card => StoredCommanderLegality(card.Payload) == "legal")
            .OrderBy(static card => TextCaseMapping.Downcase(card.Name), TextCaseMapping.BinaryComparer)
            .ThenBy(static card => card.Id.ToString(), StringComparer.Ordinal)
            .Select(static card => card.Id)
            .ToList();

        var visited = (await host.StreamAsync()).Select(static facts => Guid.Parse(facts.OracleCardId)).ToList();

        Assert.True(expected.Count > 20, $"The fixture holds {expected.Count} Commander-legal cards.");
        Assert.Equal(expected, visited);
        Assert.Contains(Atraxa, visited);
        Assert.DoesNotContain(NewmoonHerald, visited);
        Assert.DoesNotContain(CrossSourceSentinel, visited);

        // One name, two cards: the identifier decides, as text and as PostgreSQL uuid order.
        Assert.Equal(visited.IndexOf(MirrorWardenLow) + 1, visited.IndexOf(MirrorWardenHigh));
    }

    [Fact]
    public async Task CommanderLegalCardsFromAnotherGameOrProviderAreNeverVisited()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        Guid magicScryfall = Guid.Parse("c0000000-0000-4000-8000-0000000000b1"),
            magicOtherProvider = Guid.Parse("c0000000-0000-4000-8000-0000000000b2"),
            otherGameScryfall = Guid.Parse("c0000000-0000-4000-8000-0000000000b3");
        const string Payload = """{"name": "Source Probe", "legalities": {"commander": "legal"}}""";
        await fixture.ExecuteMigratorAsync(
            $$"""
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id, print_count,
                 standard_family_print_count, payload, inserted_at, updated_at)
            VALUES
                ('{{magicScryfall}}', 'mtg', 'scryfall', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{{Payload}}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{magicOtherProvider}}', 'mtg', 'other-provider', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{{Payload}}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00'),
                ('{{otherGameScryfall}}', 'other-game', 'scryfall', 'Source Probe', '{}', 'source probe', NULL, 0, 0,
                 '{{Payload}}', TIMESTAMP '2026-01-15 00:00:00', TIMESTAMP '2026-01-15 00:00:00')
            """,
            cancellationToken);
        try
        {
            var probes = (await host.StreamAsync()).Where(static facts => facts.Name == "Source Probe").ToList();

            var probe = Assert.Single(probes);
            Assert.Equal(magicScryfall.ToString(), probe.OracleCardId);
            Assert.Equal("legal", probe.Legalities!["commander"]);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync(
                $"DELETE FROM public.catalog_oracle_cards WHERE id IN ('{magicScryfall}', '{magicOtherProvider}', '{otherGameScryfall}')",
                cancellationToken);
        }
    }

    [Fact]
    public async Task ACardTheDeckReaderWithholdsIsVisitedWithItsStoredLegalities()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);

        // Catalog data dated Atraxa's first release (C16, 2016-11-11): the deck reader withholds its map.
        await host.Deck.SetCatalogDataTimeAsync(AtraxaFirstRelease);
        try
        {
            var atraxa = Assert.Single(await host.StreamAsync(), static facts => facts.OracleCardId == Atraxa.ToString());

            Assert.Empty((await host.Deck.CardsAsync([Atraxa])).Cards[Atraxa].Facts.Legalities!);
            Assert.Equal(22, atraxa.Legalities!.Count);
            Assert.Equal("legal", atraxa.Legalities["commander"]);
            Assert.Equal("not_legal", atraxa.Legalities["standard"]);
            Assert.Equal("Atraxa, Praetors' Voice", atraxa.Name);
        }
        finally
        {
            await host.Deck.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task EachVisitedRecordEqualsTheDeckReadersFactsApartFromWithholding()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        await host.Deck.SetCatalogDataTimeAsync(AtraxaFirstRelease);
        try
        {
            var visited = await host.StreamAsync();
            var deckCards = (await host.Deck.CardsAsync([.. visited.Select(static facts => Guid.Parse(facts.OracleCardId))])).Cards;

            var withheld = new List<Guid>();
            var settled = new List<Guid>();
            foreach (var facts in visited)
            {
                var id = Guid.Parse(facts.OracleCardId);
                var deckFacts = deckCards[id].Facts;

                Assert.Equal(Json(deckFacts with { Legalities = null }), Json(facts with { Legalities = null }));
                Assert.Equal("legal", facts.Legalities!["commander"]);
                if (deckFacts.Legalities!.Count == 0)
                {
                    withheld.Add(id);
                }
                else
                {
                    settled.Add(id);
                    Assert.Equal(Json(deckFacts.Legalities), Json(facts.Legalities));
                }
            }

            // Atraxa was first released on the data date; Forest long before it.
            Assert.Contains(Atraxa, withheld);
            Assert.Contains(Forest, settled);
        }
        finally
        {
            await host.Deck.SetCatalogDataTimeAsync(null);
        }
    }

    [Fact]
    public async Task SmallBatchesStreamTheSameCardsInOneReadOnlyRepeatableReadTransaction()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        var whole = (await host.StreamAsync()).Select(static facts => facts.OracleCardId).ToList();

        host.Statements.Clear();
        host.Statements.RecordTransactionModes = true;
        try
        {
            var batched = (await host.StreamAsync(batchSize: 2)).Select(static facts => facts.OracleCardId).ToList();

            Assert.Equal(whole, batched);

            // The ordered identifiers, then one read per batch of two.
            var statements = host.Statements.All;
            Assert.Equal(1 + ((whole.Count + 1) / 2), statements.Count);
            Assert.Contains("ORDER BY lower(c.name) COLLATE \"C\", c.id", statements[0], StringComparison.Ordinal);
            Assert.All(statements.Skip(1), static statement => Assert.Contains("ANY(@oracle_card_ids)", statement, StringComparison.Ordinal));

            var modes = host.Statements.TransactionModes;
            Assert.Equal(statements.Count, modes.Count);
            Assert.All(modes, static mode => Assert.Equal(("repeatable read", "on"), (mode.Isolation, mode.ReadOnly)));

            // now() is the transaction's start time, so one value means one transaction.
            Assert.Single(modes.Select(static mode => mode.TransactionStart).Distinct());
        }
        finally
        {
            host.Statements.RecordTransactionModes = false;
        }
    }

    [Fact]
    public async Task AVisitorFailureEndsTheStreamAndPropagates()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture);
        var failure = new InvalidOperationException("visitor stopped");
        var visits = 0;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => host.LegalCards(batchSize: 2).ReadAsync(
            (_, _) => ++visits == 3 ? throw failure : ValueTask.CompletedTask,
            TestContext.Current.CancellationToken));

        Assert.Same(failure, thrown);
        Assert.Equal(3, visits);
        Assert.Equal(0, host.Invalidations.Calls);
    }

    [Theory]
    [InlineData(CatalogState.Absent)]
    [InlineData(CatalogState.Incompatible)]
    public async Task AnAbsentOrIncompatibleCatalogIsUnavailableAndVisitsNothing(CatalogState state)
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(state));
        var visits = 0;

        var result = await host.LegalCards().ReadAsync(
            (_, _) =>
            {
                visits++;
                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(new CatalogCommanderLegalCardsResult.Unavailable(state), result);
        Assert.Equal(0, visits);
        Assert.Empty(host.Statements.All);
    }

    [Fact]
    public async Task ACatalogThatIsNotReadyStillStreamsWhatItHolds()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.NotReady));

        Assert.Contains(await host.StreamAsync(), static facts => facts.OracleCardId == Atraxa.ToString());
    }

    [Fact]
    public async Task APrivilegeLostAfterReadinessIsUnavailableAndDropsTheCachedState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.Available));
        var visits = 0;

        await fixture.ExecuteMigratorAsync("REVOKE SELECT ON TABLE public.catalog_oracle_cards FROM grimoire_web", cancellationToken);
        try
        {
            var result = await host.LegalCards().ReadAsync(
                (_, _) =>
                {
                    visits++;
                    return ValueTask.CompletedTask;
                },
                cancellationToken);

            Assert.Equal(new CatalogCommanderLegalCardsResult.Unavailable(CatalogState.Incompatible), result);
            Assert.Equal(0, visits);
            Assert.Equal(1, host.Invalidations.Calls);
        }
        finally
        {
            await fixture.ExecuteMigratorAsync("GRANT SELECT ON TABLE public.catalog_oracle_cards TO grimoire_web", cancellationToken);
        }

        Assert.NotEmpty(await host.StreamAsync());
    }

    /// <summary>
    /// A privilege lost after the first visit cannot be answered as unavailable, because the
    /// caller already holds part of the stream: the failure propagates and the cached state is
    /// dropped. PostgreSQL does not reliably refuse a later statement in a transaction that
    /// already holds the table's lock, so the next batch read fails with an injected
    /// <c>42501</c> instead of a revoke.
    /// </summary>
    [Fact]
    public async Task APrivilegeLostMidStreamPropagatesAndDropsTheCachedState()
    {
        await using var host = await PlaytestCatalogTestHost.CreateAsync(fixture, new FakeCatalogReadiness(CatalogState.Available));
        var denied = new PostgresException(
            "permission denied for table catalog_oracle_cards",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.InsufficientPrivilege);
        var visits = 0;

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => host.LegalCards(batchSize: 1).ReadAsync(
            (_, _) =>
            {
                if (++visits == 1)
                {
                    host.Faults.Arm(denied);
                }

                return ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken));

        Assert.Contains(denied, Chain(thrown));
        Assert.Equal(1, visits);
        Assert.Equal(1, host.Invalidations.Calls);
    }

    private static IEnumerable<Exception> Chain(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    private static string? StoredCommanderLegality(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("legalities", out var legalities) &&
               legalities.ValueKind == JsonValueKind.Object &&
               legalities.TryGetProperty("commander", out var commander) &&
               commander.ValueKind == JsonValueKind.String
            ? commander.GetString()
            : null;
    }

    private static string Json<T>(T value)
    {
        return JsonSerializer.Serialize(value);
    }
}
