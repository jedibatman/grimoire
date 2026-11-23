using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The catalog replacement re-proofs (migrate-collection task 4.2, design Decisions 2, 5, and
/// 10) through the real import finalize, on a Phoenix-migrated database adopted through
/// <c>migrate</c> and, for the concurrency interleavings, on the created database too. Every
/// replacement here is a real snapshot import through the Catalog import contract with a
/// fixture source; none is emulated.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionCatalogReplacementAdoptedPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Transport = TargetDiagnosticEvents.CollectionPublicTransport;
    private const string Locale = DisplayLocales.EnglishUnitedStates;
    private const string Prints = "public.catalog_prints";
    private const string Cards = "public.cards";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Decision 10's re-proof on the adopted path: the Phoenix-migrated database is adopted
    /// (marker and collection shape both <c>adopted</c>), and the real finalize unlinks P2's
    /// copies of both owners, keeping every other column, while P1's copies stay as they were.
    /// </summary>
    [Fact]
    public async Task OnTheAdoptedDatabaseTheReplacementUnlinksRemovedPrintsAndKeepsEverythingElse()
    {
        await using var database = await CreateAdoptedAsync(fixture, Cancellation);
        Assert.Equal("adopted", await database.Catalog.ScalarAsync<string>(
            "SELECT origin FROM grimoire_platform.target_database_marker", Cancellation));
        Assert.Equal(("v1", CollectionShapeStep.OriginAdopted), (
            await database.Catalog.ScalarAsync<string>("SELECT manifest_version FROM grimoire_platform.target_shape_versions WHERE shape = 'collection'", Cancellation),
            await database.Catalog.ScalarAsync<string>("SELECT origin FROM grimoire_platform.target_shape_versions WHERE shape = 'collection'", Cancellation)));

        var owner = await database.AddOwnerAsync(Cancellation);
        var other = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation, printId: P1);
        await database.InsertCopiesAsync(owner, 3, Cancellation, collectorNumber: "162", printId: P2, condition: "damaged", notes: "binder", insertedAt: new DateTime(2026, 2, 1, 0, 0, 0));
        await database.InsertCopiesAsync(other, 1, Cancellation, collectorNumber: "162", printId: P2, finish: "foil");
        await database.InsertCopiesAsync(other, 1, Cancellation, printId: P1);
        await database.Catalog.ExecuteAsync($"UPDATE public.cards SET updated_at = inserted_at + interval '1 day' WHERE catalog_print_id = '{P2}'", Cancellation);
        var before = await database.CopiesAsync(Cancellation);

        var import = await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3);

        Assert.Equal(CatalogImportOutcome.Completed, import.Outcome);
        Assert.Equal(0L, await database.Catalog.ScalarAsync<long>($"SELECT count(*) FROM public.catalog_prints WHERE id = '{P2}'", Cancellation));
        var after = await database.CopiesAsync(Cancellation);
        Assert.Equal(
            before.Select(static copy => copy.CatalogPrintId == P2 ? copy with { CatalogPrintId = null } : copy),
            after);

        var reads = database.Reads();
        var list = await reads.ListAsync(owner, CollectionSort.NameIdentity, Locale, Cancellation);
        Assert.Equal(2, list.Cards.Count);
        var unlinked = list.Cards.Single(static card => card.CatalogPrintId is null);
        Assert.Equal((3, CollectionValuationStatus.MissingPrice), (unlinked.CopyCount, unlinked.ValuationStatus));
        var linked = list.Cards.Single(static card => card.CatalogPrintId == P1);
        Assert.Equal((2, CollectionValuationStatus.Priced), (linked.CopyCount, linked.ValuationStatus));

        var otherList = await reads.ListAsync(other, CollectionSort.NameIdentity, Locale, Cancellation);
        Assert.Equal(2, otherList.Cards.Count);
        var otherUnlinked = otherList.Cards.Single(static card => card.CatalogPrintId is null);
        Assert.Equal((1, CollectionValuationStatus.MissingPrice), (otherUnlinked.CopyCount, otherUnlinked.ValuationStatus));
        Assert.Equal(1, otherList.Cards.Single(static card => card.CatalogPrintId == P1).CopyCount);

        var service = database.Mutations();
        var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, unlinked.Id, Json("""{"quantity":3}"""), Transport, Locale, Cancellation));
        Assert.Equal(["must reference a catalog print for Magic entries"], refused.Errors["catalog_print_id"]);
        Assert.Equal(after, await database.CopiesAsync(Cancellation));

        var relinked = Assert.IsType<CollectionMutationOutcome.Succeeded>(await service.UpdateAsync(
            owner, unlinked.Id, Json($$"""{"catalog_print_id":"{{P1}}"}"""), Transport, Locale, Cancellation));
        Assert.Equal((P1, "161", 3, "binder"), (relinked.Card.CatalogPrintId!.Value, relinked.Card.CollectorNumber, relinked.Card.CopyCount, relinked.Card.Notes));
        Assert.Equal(
            after.Where(copy => copy.UserId == other),
            await database.CopiesAsync(Cancellation, other));
    }

    /// <summary>
    /// A create holding P2's key share (after print resolution) blocks the real finalize's
    /// delete of P2 until it commits; the replacement then unlinks the new copies, and
    /// neither side errors.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreateHoldingP2BlocksTheRealReplacementUntilItCommits(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var create = Background(() => database.Mutations().CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P2}}","quantity":2,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3));
        await database.WaitForLockWaitersAsync(1, Prints, Cancellation);
        Assert.False(replacement.IsCompleted);
        Assert.Equal(0L, await WaitersAsync(database, Cards));
        gate.Open();

        var created = Assert.IsType<CollectionMutationOutcome.Succeeded>(await create);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        Assert.Equal(P2, created.Card.CatalogPrintId);
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(2, copies.Count);
        Assert.All(copies, static copy => Assert.Equal((null, "Lightning Bolt", "162", "nonfoil"), (copy.CatalogPrintId, copy.Name, copy.CollectorNumber, copy.Finish)));
        Assert.Equal((0, 0), (database.EventCount(1713), database.EventCount(1714)));
    }

    /// <summary>A create that resolves P2 after the real replacement committed fails validation.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACreateAfterTheRealReplacementFailsValidation(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        Assert.Equal(CatalogImportOutcome.Completed, (await database.ReplaceCatalogAsync(Cancellation, PrintA1, PrintB3)).Outcome);

        var refused = Assert.IsType<CollectionMutationOutcome.Invalid>(await database.Mutations().CreateAsync(
            owner, Json($$"""{"catalog_print_id":"{{P2}}","quantity":2,"finish":"nonfoil"}"""), Transport, Locale, Cancellation));

        Assert.Equal(["does not reference a known catalog print"], refused.Errors["catalog_print_id"]);
        Assert.Empty(await database.CopiesAsync(Cancellation));
    }

    /// <summary>
    /// The real-import form of the first update interleaving: an update of a P2 group to P3
    /// is held after P3's key share and before any row lock, while the real finalize removes
    /// both P2 and P3. The finalize's single delete statement waits on P3's tuple and holds no
    /// collection row (its <c>SET NULL</c> cascades fire only at the statement's end), so the
    /// update locks and rewrites its rows unopposed and commits; the delete then proceeds and
    /// its cascades unlink the updated group. No <c>40P01</c> is possible on this path: the
    /// serial order is the update, then the replacement.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateHeldAfterThePrintKeyShareMakesTheRealReplacementWaitWithoutADeadlock(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[0], Json($$"""{"catalog_print_id":"{{P3}}","quantity":3,"finish":"etched"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1));
        await database.WaitForLockWaitersAsync(1, Prints, Cancellation);

        // The replacement waits on a print, never on a collection row, while the update holds
        // only the owner lock and P3's key share.
        Assert.False(replacement.IsCompleted);
        Assert.False(update.IsCompleted);
        Assert.Equal(0L, await WaitersAsync(database, Cards));
        gate.Open();

        var updated = Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card;
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        Assert.Equal((P3, 3), (updated.CatalogPrintId!.Value, updated.CopyCount));
        Assert.Equal((0, 0), (database.EventCount(1713), database.EventCount(1714)));
        Assert.Equal(0L, await database.Catalog.ScalarAsync<long>(
            $"SELECT count(*) FROM public.catalog_prints WHERE id IN ('{P2}', '{P3}')", Cancellation));

        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(3, copies.Count);
        Assert.Equal(ids, copies.Take(2).Select(static copy => copy.Id));
        Assert.All(copies, static copy => Assert.Equal(
            (null, "Counterspell", "55", "etched", 1),
            (copy.CatalogPrintId, copy.Name, copy.CollectorNumber, copy.Finish, copy.Quantity)));
    }

    /// <summary>
    /// The update locks P3 and the group rows before the real replacement starts: the
    /// replacement waits on P3, then unlinks the updated group.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateHoldingP3AndTheRowsMakesTheRealReplacementWait(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[0], Json($$"""{"catalog_print_id":"{{P3}}","quantity":3,"finish":"etched"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1));
        await database.WaitForLockWaitersAsync(1, Prints, Cancellation);
        Assert.False(replacement.IsCompleted);
        Assert.Equal(0L, await WaitersAsync(database, Cards));
        gate.Open();

        Assert.Equal(P3, Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card.CatalogPrintId);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        Assert.Equal((0, 0), (database.EventCount(1713), database.EventCount(1714)));
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(3, copies.Count);
        Assert.Equal(ids, copies.Take(2).Select(static copy => copy.Id));
        Assert.All(copies, static copy => Assert.Equal((null, "Counterspell", "55", "etched"), (copy.CatalogPrintId, copy.Name, copy.CollectorNumber, copy.Finish)));
    }

    /// <summary>
    /// The one real-import interleaving in which the replacement waits on collection rows: an
    /// update of a P2 group to the kept P1 holds the rows, so the finalize's delete of P2
    /// finishes and its end-of-statement cascade then waits on those rows. The cascade
    /// re-checks the committed rows, finds them on P1, and leaves them linked.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateToAKeptPrintHoldingTheRowsMakesTheCascadeWaitOnTheRows(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterRowsLocked);

        var update = Background(() => database.Mutations().UpdateAsync(
            owner, ids[0], Json($$"""{"catalog_print_id":"{{P1}}"}"""), Transport, Locale, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Background(() => database.ReplaceCatalogAsync(Cancellation, PrintA1));
        await database.WaitForLockWaitersAsync(1, Cards, Cancellation);
        Assert.False(replacement.IsCompleted);
        gate.Open();

        Assert.Equal(P1, Assert.IsType<CollectionMutationOutcome.Succeeded>(await update).Card.CatalogPrintId);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        Assert.Equal((0, 0), (database.EventCount(1713), database.EventCount(1714)));
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(ids, copies.Select(static copy => copy.Id));
        Assert.All(copies, static copy => Assert.Equal((P1, "161"), (copy.CatalogPrintId!.Value, copy.CollectorNumber)));
    }

    /// <summary>
    /// The real replacement commits first: the update's re-verification sees the unlinked
    /// group, and both a move to a removed print and an update without a print are refused.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnUpdateAfterTheRealReplacementSeesTheUnlinkedGroup(bool adopted)
    {
        await using var database = await OpenAsync(adopted);
        var owner = await database.AddOwnerAsync(Cancellation);
        var ids = await database.InsertCopiesAsync(owner, 2, Cancellation, collectorNumber: "162", printId: P2);
        Assert.Equal(CatalogImportOutcome.Completed, (await database.ReplaceCatalogAsync(Cancellation, PrintA1)).Outcome);
        var before = await database.CopiesAsync(Cancellation, owner);
        var service = database.Mutations();

        var toRemoved = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, ids[0], Json($$"""{"catalog_print_id":"{{P3}}","quantity":3}"""), Transport, Locale, Cancellation));
        var unchanged = Assert.IsType<CollectionMutationOutcome.Invalid>(await service.UpdateAsync(
            owner, ids[0], Json("""{"quantity":3}"""), Transport, Locale, Cancellation));

        Assert.Equal(["does not reference a known catalog print"], toRemoved.Errors["catalog_print_id"]);
        Assert.Equal(["must reference a catalog print for Magic entries"], unchanged.Errors["catalog_print_id"]);
        Assert.All(before, static copy => Assert.Null(copy.CatalogPrintId));
        Assert.Equal(before, await database.CopiesAsync(Cancellation, owner));
    }

    private Task<CollectionTestDatabase> OpenAsync(bool adopted) =>
        adopted ? CreateAdoptedAsync(fixture, Cancellation) : CreateAsync(fixture, Cancellation);

    /// <summary>The backends of this test database waiting right now on a row or table lock of <paramref name="relation"/>.</summary>
    private static Task<long> WaitersAsync(CollectionTestDatabase database, string relation) =>
        database.Catalog.ScalarAsync<long>(
            $"""
            SELECT count(DISTINCT a.pid)
            FROM pg_catalog.pg_stat_activity AS a
            JOIN pg_catalog.pg_locks AS l ON l.pid = a.pid
            WHERE a.datname = pg_catalog.current_database()
              AND a.wait_event_type = 'Lock'
              AND l.database = (SELECT d.oid FROM pg_catalog.pg_database AS d WHERE d.datname = pg_catalog.current_database())
              AND l.relation = '{relation}'::pg_catalog.regclass
              AND (l.locktype = 'tuple' OR NOT l.granted)
            """,
            Cancellation);
}
