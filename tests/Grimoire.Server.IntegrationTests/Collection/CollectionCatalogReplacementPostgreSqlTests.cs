using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The catalog replacement re-proofs (migrate-collection design Decisions 5 and 10) on the
/// target import path: the <c>ON DELETE SET NULL</c> handoff, create racing the replacement,
/// and update racing a replacement that removes both the group's print and the requested one,
/// in each interleaving.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionCatalogReplacementPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Transport = TargetDiagnosticEvents.CollectionPublicTransport;
    private const string Locale = DisplayLocales.EnglishUnitedStates;

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AReplacementUnlinksRemovedPrintsAndKeepsEverythingElse()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 3, Cancellation, collectorNumber: "162", printId: P2, condition: "damaged", notes: "binder");
        await database.InsertCopiesAsync(other, 1, Cancellation, collectorNumber: "162", printId: P2);
        await database.InsertCopiesAsync(other, 1, Cancellation, printId: P1);
        var before = await database.CopiesAsync(Cancellation);

        var import = await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3);

        Assert.Equal(CatalogImportOutcome.Completed, import.Outcome);
        var after = await database.CopiesAsync(Cancellation);
        Assert.Equal(
            before.Select(static copy => copy.CatalogPrintId == P2 ? copy with { CatalogPrintId = null } : copy),
            after);

        var list = await database.Reads().ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation);
        Assert.Equal(2, list.Cards.Count);
        var unlinked = list.Cards.Single(static card => card.CatalogPrintId is null);
        Assert.Equal((3, CollectionValuationStatus.MissingPrice), (unlinked.CopyCount, unlinked.ValuationStatus));
        Assert.Equal(2, list.Cards.Single(static card => card.CatalogPrintId == P1).CopyCount);

        var service = database.Mutations();
        var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, unlinked.Id, CollectionTestDatabase.Json("""{"quantity":3}"""), Transport, Locale, Cancellation));
        var relinked = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, unlinked.Id, CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P1}}"}"""), Transport, Locale, Cancellation));

        Assert.Equal(["must reference a catalog print for Magic entries"], refused.Errors["catalog_print_id"]);
        Assert.Equal((P1, "161", 3, "binder"), (relinked.Card.CatalogPrintId!.Value, relinked.Card.CollectorNumber, relinked.Card.CopyCount, relinked.Card.Notes));
    }

    /// <summary>
    /// A create holding P2's key share blocks the replacement's delete of P2 until it commits;
    /// the replacement then unlinks the new copies, and neither side errors.
    /// </summary>
    [Fact]
    public async Task ACreateHoldingThePrintBlocksTheReplacementUntilItCommits()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var create = Background(() => database.Mutations().CreateAsync(
            owner, CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P2}}","quantity":2,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3));
        await database.WaitForLockWaitersAsync(1, "public.catalog_prints", Cancellation);
        Assert.False(replacement.IsCompleted);
        gate.Open();

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await create);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        Assert.Equal(P2, created.Card.CatalogPrintId);
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(2, copies.Count);
        Assert.All(copies, static copy => Assert.Equal((null, "Lightning Bolt", "162"), (copy.CatalogPrintId, copy.Name, copy.CollectorNumber)));
    }

    [Fact]
    public async Task ACreateAfterTheReplacementFailsValidation()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3);

        var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner, CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P2}}","quantity":2,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));

        Assert.Equal(["does not reference a known catalog print"], refused.Errors["catalog_print_id"]);
        Assert.Empty(await database.CopiesAsync(Cancellation));
    }

    /// <summary>
    /// The deadlock interleaving: the update holds P3's key share; the replacement deletes P2
    /// (its cascade locking the group rows); the update then waits on the rows; and the
    /// replacement then waits on P3. Catalog finalize deletes every removed print in one
    /// statement whose cascades fire at its end, so it cannot form this cycle; the replacement
    /// is emulated here by deleting P2 and P3 in separate statements of one transaction.
    /// PostgreSQL runs the deadlock check in a waiting session once that session's own
    /// <c>deadlock_timeout</c> elapses and aborts the session that finds the cycle, so each
    /// case picks its victim by giving it the shorter timeout: the update's new web-role
    /// connection reads a role setting, and the replacement session sets its own.
    /// </summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task UpdateRacingAReplacementThatDeadlocksEndsInOneSerialOrder(bool adopted, bool updateIsTheVictim)
    {
        await using var database = adopted ? await CreateAdoptedAsync(fixture, Cancellation) : await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var (updateTimeout, replacementTimeout) = updateIsTheVictim ? ("5s", "30s") : ("30s", "50ms");
        await database.Catalog.ExecuteAsync(
            $"ALTER ROLE {PostgreSqlFixture.TargetWeb} IN DATABASE {PostgreSqlFixture.TargetDatabase} SET deadlock_timeout = '{updateTimeout}'",
            Cancellation);
        // A role setting applies only to new sessions; close the pooled ones so the mutation opens one.
        fixture.ClearPools();
        Assert.Equal(updateTimeout, await WebRoleDeadlockTimeoutAsync());
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[0], CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P3}}","quantity":3,"finish":"etched"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        await using var replacement = await database.Catalog.OpenAdminAsync(Cancellation);
        await Execute(replacement, $"SET deadlock_timeout = '{replacementTimeout}'; BEGIN; DELETE FROM public.catalog_prints WHERE id = '{P2}'");
        gate.Open();
        // The update waits on the rows the cascade locked; only then does the replacement wait on P3.
        await database.WaitForLockWaitersAsync(1, "public.cards", Cancellation);
        var deleteP3 = Execute(replacement, $"DELETE FROM public.catalog_prints WHERE id = '{P3}'");

        bool replacementWon;
        try
        {
            await deleteP3;
            await Execute(replacement, "COMMIT");
            replacementWon = true;
        }
        catch (PostgresException exception) when (exception.SqlState == "40P01")
        {
            await Execute(replacement, "ROLLBACK");
            replacementWon = false;
        }

        var outcome = await update;
        var copies = await database.CopiesAsync(Cancellation, owner);
        var remainingPrints = await database.Catalog.ScalarAsync<long>(
            $"SELECT count(*) FROM public.catalog_prints WHERE id IN ('{P2}', '{P3}')", Cancellation);
        Assert.Equal(updateIsTheVictim, replacementWon);
        if (updateIsTheVictim)
        {
            // The update was the victim: its one retry sees P3 gone and the group unlinked.
            var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(outcome);
            Assert.Equal(["does not reference a known catalog print"], refused.Errors["catalog_print_id"]);
            Assert.Equal("deadlock", Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713).Properties["reason"]);
            Assert.Equal(ids, copies.Select(static copy => copy.Id));
            Assert.All(copies, static copy => Assert.Equal((null, "nonfoil", "Lightning Bolt", "162"), (copy.CatalogPrintId, copy.Finish, copy.Name, copy.CollectorNumber)));
            Assert.Equal(0L, remainingPrints);
        }
        else
        {
            // The replacement was the victim: the catalog keeps P2 and P3, and the group is as the update wrote it.
            var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(outcome).Card;
            Assert.Equal((ids[0], P3, 3), (updated.Id, updated.CatalogPrintId!.Value, updated.CopyCount));
            Assert.Equal(0, database.EventCount(1713));
            Assert.Equal(3, copies.Count);
            Assert.Contains(ids[0], copies.Select(static copy => copy.Id));
            Assert.All(copies, static copy => Assert.Equal((P3, "etched", "Counterspell", "55"), (copy.CatalogPrintId!.Value, copy.Finish, copy.Name, copy.CollectorNumber)));
            Assert.Equal(2L, remainingPrints);
        }
    }

    /// <summary>The update locks P3 and the rows first: the real replacement waits, then unlinks the updated group.</summary>
    [Fact]
    public async Task AnUpdateHoldingTheRowsMakesTheReplacementWait()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[0], CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P3}}","quantity":3,"finish":"etched"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1));
        await database.WaitForLockWaitersAsync(1, "public.catalog_prints", Cancellation);
        gate.Open();

        Assert.Equal(P3, Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card.CatalogPrintId);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(3, copies.Count);
        Assert.All(copies, static copy => Assert.Equal((null, "Counterspell", "55", "etched"), (copy.CatalogPrintId, copy.Name, copy.CollectorNumber, copy.Finish)));
    }

    /// <summary>The replacement commits first: the update sees the unlinked group and is refused.</summary>
    [Fact]
    public async Task AnUpdateAfterTheReplacementSeesTheUnlinkedGroup()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        await database.ReplaceCatalogAsync(Cancellation, PrintA1);
        var service = database.Mutations();

        var toRemoved = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, ids[0], CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P3}}","quantity":3}"""), Transport, Locale, Cancellation));
        var unchanged = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, ids[0], CollectionTestDatabase.Json("""{"quantity":3}"""), Transport, Locale, Cancellation));

        Assert.Equal(["does not reference a known catalog print"], toRemoved.Errors["catalog_print_id"]);
        Assert.Equal(["must reference a catalog print for Magic entries"], unchanged.Errors["catalog_print_id"]);
        Assert.Equal(2, (await database.CopiesAsync(Cancellation, owner)).Count);
    }

    /// <summary>
    /// The replacement commits between the update's unlocked read and its row locks: the
    /// locked rows are recomputed, and a print the update itself locked still applies.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacementBetweenReadAndLockIsReverified(bool adopted)
    {
        await using var database = adopted ? await CreateAdoptedAsync(fixture, Cancellation) : await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[1], CollectionTestDatabase.Json($$"""{"catalog_print_id":"{{P1}}"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        // The replacement's removal of P2, committed; the update holds only P1's key share.
        await database.Catalog.ExecuteAsync($"DELETE FROM public.catalog_prints WHERE id = '{P2}'", Cancellation);
        gate.Open();

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card;
        Assert.Equal((P1, "161", 2), (updated.CatalogPrintId!.Value, updated.CollectorNumber, updated.CopyCount));
        Assert.Equal(0, database.EventCount(1713));
    }

    /// <summary>The <c>deadlock_timeout</c> a new web-role connection, as the mutation opens, starts with.</summary>
    private async Task<string> WebRoleDeadlockTimeoutAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand("SHOW deadlock_timeout", connection);
        return (string)(await command.ExecuteScalarAsync(Cancellation))!;
    }

    private static async Task Execute(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
