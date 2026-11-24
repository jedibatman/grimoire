using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Decks.CatalogReplacement.DeckCatalogReplacementDatabase;

namespace Grimoire.Server.IntegrationTests.Decks.CatalogReplacement;

/// <summary>
/// "Deck Rows Across Catalog Replacement": each scenario runs a real snapshot import through
/// the catalog import engine against a migrated database holding deck, commander, and banlist
/// rows that reference the prints and Oracle cards the replacement removes. Every other deck
/// and banlist row must compare equal, column for column, before and after.
/// </summary>
[Collection(DeckCatalogReplacementPostgreSqlTestGroup.Name)]
public sealed class DeckCatalogReplacementPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CatalogPrintId = "catalog_print_id";
    private const string OracleCardId = "oracle_card_id";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Scenario "Replace a catalog that drops a referenced print": A2 is the exact print of
    /// entry E1 and commander K2 and of nothing else. The import completes, both exact-print
    /// preferences become null, and every other column of both rows, and every other row,
    /// is unchanged.
    /// </summary>
    [Fact]
    public async Task DroppingAReferencedPrintNullsTheExactPrintOfTheEntryAndTheCommanderOnly()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var before = await database.RowsAsync(Cancellation);
        Assert.Equal(A2.ToString(), before.Column(DeckEntries, E1, CatalogPrintId));
        Assert.Equal(A2.ToString(), before.Column(DeckCommanders, K2, CatalogPrintId));

        var result = await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB1, PrintC1);

        Assert.Equal(CatalogImportOutcome.Completed, result.Outcome);
        Assert.Equal(
            [A1.ToString(), B1.ToString(), C1.ToString()],
            await database.Catalog.PrintIdsAsync(Cancellation));
        Assert.Equal(3L, await database.Catalog.CountAsync("public.catalog_oracle_cards", Cancellation));
        DeckRows.Equal(
            before
                .WithNull(DeckEntries, E1, CatalogPrintId)
                .WithNull(DeckCommanders, K2, CatalogPrintId),
            await database.RowsAsync(Cancellation));
        Assert.Equal("completed", (await database.Catalog.AuditsAsync(Cancellation))[^1].Status);
    }

    /// <summary>
    /// Scenario "Replace a catalog that drops a referenced Oracle card": Oracle B is referenced
    /// by entry E4, by commander K3 (whose exact print B1 goes too), and by the resolved banlist
    /// entry BE1. The import completes, E4 and K3 are deleted, BE1 remains with a null Oracle
    /// card and every other column unchanged, and every other row is unchanged.
    /// </summary>
    [Fact]
    public async Task DroppingAReferencedOracleCardDeletesTheEntryAndCommanderAndUnresolvesTheBanlistEntry()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var before = await database.RowsAsync(Cancellation);
        Assert.Equal(OracleB.ToString(), before.Column(DeckEntries, E4, OracleCardId));
        Assert.Equal(OracleB.ToString(), before.Column(DeckCommanders, K3, OracleCardId));
        Assert.Equal(OracleB.ToString(), before.Column(BanlistEntries, BE1, OracleCardId));

        var result = await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintA2, PrintC1);

        Assert.Equal(CatalogImportOutcome.Completed, result.Outcome);
        Assert.Equal(0L, await database.Catalog.ScalarAsync<long>(
            $"SELECT count(*) FROM public.catalog_oracle_cards WHERE id = '{OracleB}'", Cancellation));
        Assert.Equal(0L, await database.Catalog.ScalarAsync<long>(
            $"SELECT count(*) FROM public.catalog_prints WHERE id = '{B1}'", Cancellation));
        var after = await database.RowsAsync(Cancellation);
        DeckRows.Equal(
            before
                .Without(DeckEntries, E4)
                .Without(DeckCommanders, K3)
                .WithNull(BanlistEntries, BE1, OracleCardId),
            after);
        Assert.Equal("resolved", after.Column(BanlistEntries, BE1, "resolution_status"));
        Assert.Equal("completed", (await database.Catalog.AuditsAsync(Cancellation))[^1].Status);
    }

    /// <summary>
    /// Scenario "Replace a catalog that collides a deck entry" (owner decision OD-3): Deck 1 has
    /// both E1 (mainboard, Oracle A, exact print A2) and E6 (mainboard, Oracle A, no exact
    /// print). Removing A2 would set E1's print to null and duplicate E6 under the partial
    /// unique index, so the import rolls back: the engine rethrows the unique violation, the
    /// audit is failed with a bounded error naming the index, and the catalog and every deck
    /// and banlist row are unchanged. The documented recovery (remove one of the two entries,
    /// then rerun) then completes.
    /// </summary>
    [Fact]
    public async Task ACollidingExactPrintRollsTheReplacementBackAndFailsItsAudit()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        await database.ExecuteMigratorAsync(
            $"""
            INSERT INTO public.deck_entries (id, section, quantity, deck_id, oracle_card_id, inserted_at, updated_at, catalog_print_id)
            VALUES ('{E6}', 'mainboard', 1, '{Deck1}', '{OracleA}', '2026-02-05 10:00:06', '2026-02-06 10:00:06', NULL)
            """,
            Cancellation);
        var catalogBefore = await database.Catalog.CatalogDigestAsync(Cancellation);
        var rowsBefore = await database.RowsAsync(Cancellation);
        var auditsBefore = await database.Catalog.AuditsAsync(Cancellation);
        var seed = Assert.Single(auditsBefore);
        Assert.Equal("completed", seed.Status);

        var failure = await Assert.ThrowsAsync<PostgresException>(
            () => database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB1, PrintC1));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, failure.SqlState);
        Assert.Equal(EntryUniquenessIndex, failure.ConstraintName);
        Assert.Equal("deck_entries", failure.TableName);

        var audits = await database.Catalog.AuditsAsync(Cancellation);
        Assert.Equal(2, audits.Count);
        Assert.Equal(seed, audits[0]);
        var failed = audits[1];
        Assert.Equal("failed", failed.Status);
        Assert.NotNull(failed.FinishedAt);
        Assert.Null(failed.PrintCount);
        Assert.NotNull(failed.ErrorSummary);
        Assert.Contains(EntryUniquenessIndex, failed.ErrorSummary, StringComparison.Ordinal);
        Assert.InRange(failed.ErrorSummary.Length, 1, CatalogAuditText.MaxErrorSummaryLength);
        Assert.Contains(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1561);

        Assert.Equal(catalogBefore, await database.Catalog.CatalogDigestAsync(Cancellation));
        Assert.Equal(
            [A1.ToString(), A2.ToString(), B1.ToString(), C1.ToString()],
            await database.Catalog.PrintIdsAsync(Cancellation));
        DeckRows.Equal(rowsBefore, await database.RowsAsync(Cancellation));

        // Recovery: remove one of the two entries, then rerun the import.
        await database.ExecuteMigratorAsync($"DELETE FROM public.deck_entries WHERE id = '{E6}'", Cancellation);
        var recovered = await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB1, PrintC1);

        Assert.Equal(CatalogImportOutcome.Completed, recovered.Outcome);
        Assert.Equal("completed", (await database.Catalog.AuditsAsync(Cancellation))[^1].Status);
        DeckRows.Equal(
            rowsBefore
                .Without(DeckEntries, E6)
                .WithNull(DeckEntries, E1, CatalogPrintId)
                .WithNull(DeckCommanders, K2, CatalogPrintId),
            await database.RowsAsync(Cancellation));
    }
}
