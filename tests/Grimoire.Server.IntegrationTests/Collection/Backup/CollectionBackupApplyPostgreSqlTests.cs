using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Features.Collection.Internal.Reading;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Grimoire.Server.Features.Collection.Internal.Backup.CollectionBackupFormat;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// The backup apply against PostgreSQL (design Decisions 5 to 9 and 14, Account Marker):
/// an owner change, a catalog replacement, a removed print, or a forged fingerprint between
/// preview and apply is stale and writes nothing, and the hold blocks a print's removal; an
/// incomplete rebuild is incomplete, after the stale check; a deadlock retries once under the
/// kind token <c>backup</c>; a fault after the deletes rolls everything back; observers hear one
/// <c>Update</c> only when a copy changed; restored copies are valued as stored; a row id
/// another account holds, and every row of another account's file, is written under a fresh
/// id; replace deletes exactly the copies the file lacks, and every copy for another account's
/// file; every statement on
/// <c>public.cards</c> carries the owner; and a plan only reads.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionBackupApplyPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Transport = DiagnosticEvents.CollectionBrowserTransport;

    private static readonly Guid Bolt = Guid.Parse("b14fae63-2e82-49c1-8e62-d84a65f27479");

    private static readonly Guid Counterspell = Guid.Parse("3a8c2e5d-9f41-4b7a-a2c6-5e0d1f7b8c93");

    private static readonly DateTime Time = CollectionBackupStates.Instant(Timestamp);

    private static readonly DateTime Later = Time.AddDays(1);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static Guid Owner => CollectionBackupDatabase.Owner;

    private static string OwnerMarker => CollectionBackupContractFixtures.AccountMarkers.Owner;

    private static string OtherMarker => CollectionBackupContractFixtures.AccountMarkers.OtherOwner;

    // Stale and incomplete.

    [Theory]
    [InlineData("edit")]
    [InlineData("create")]
    [InlineData("delete")]
    public async Task AnOwnerChangeBetweenPreviewAndApplyIsStaleAndWritesNothing(string change)
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1), Stored(2)], Cancellation);
        var file = File(BoltCopy(1, Later, "\"edited\""), BoltCopy(3));
        var preview = await PreviewAsync(database, file, MergeMode);
        Assert.True(preview.Complete);

        var sql = change switch
        {
            "edit" => $"UPDATE public.cards SET notes = 'changed', updated_at = updated_at + interval '1 second' WHERE id = '{Id(2)}'",
            "create" => $"INSERT INTO public.cards (id, game, name, finish, condition, quantity, user_id, inserted_at, updated_at) VALUES ('{Id(9)}', 'other', 'New', 'nonfoil', 'near_mint', 1, '{Owner}', now(), now())",
            _ => $"DELETE FROM public.cards WHERE id = '{Id(2)}'"
        };
        await database.Catalog.ExecuteAsync(sql, Cancellation);
        var changed = await database.CopiesAsync(Owner, Cancellation);

        var outcome = await ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Equal(changed, await database.CopiesAsync(Owner, Cancellation));
        var refused = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1754);
        Assert.Contains("outcome=stale mode=merge reason=preview_fingerprint", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACatalogReplacementRemovingAResolvedPrintIsStale()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var file = File(BoltCopy(1));
        var preview = await PreviewAsync(database, file, MergeMode);

        await database.ReplaceCatalogAsync(Cancellation, [.. CatalogWithout(Bolt)]);
        var outcome = await ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Empty(await database.CopiesAsync(Owner, Cancellation));
    }

    [Fact]
    public async Task APrintRemovedBetweenResolutionAndTheHoldIsStale()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var file = File(BoltCopy(1));
        var preview = await PreviewAsync(database, file, MergeMode);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var apply = Task.Run(() => ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint), Cancellation);
        await gate.WaitReachedAsync(Cancellation);
        await database.ReplaceCatalogAsync(Cancellation, [.. CatalogWithout(Bolt)]);
        gate.Open();

        Assert.Equal(new CollectionImportApplyOutcome.Stale("catalog_reference"), await apply);
        Assert.Empty(await database.CopiesAsync(Owner, Cancellation));
        var refused = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1754);
        Assert.Contains("outcome=stale mode=merge reason=catalog_reference", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Once the apply holds its prints, a catalog replacement that removes one waits for the
    /// apply to commit, so a print cannot disappear between the hold and the write; the
    /// replacement then unlinks the restored copy.
    /// </summary>
    [Fact]
    public async Task TheHoldBlocksAPrintRemovalUntilTheApplyCommits()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var file = File(BoltCopy(1));
        var preview = await PreviewAsync(database, file, MergeMode);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterInsert);

        var apply = Task.Run(() => ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint), Cancellation);
        await gate.WaitReachedAsync(Cancellation);
        var replacement = Task.Run(() => database.ReplaceCatalogAsync(Cancellation, [.. CatalogWithout(Bolt)]), Cancellation);
        await database.WaitForLockWaitersAsync(1, "public.catalog_prints", Cancellation);
        Assert.False(replacement.IsCompleted);
        gate.Open();

        var applied = Assert.IsType<CollectionImportApplyOutcome.Applied>(await apply);
        Assert.Equal(1, Assert.IsType<GrimoireBackupImportApplied>(applied.Result).CopiesCreated);
        Assert.Equal(CatalogImportOutcome.Completed, (await replacement).Outcome);
        var copy = Assert.Single(await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal((Guid.Parse(Id(1)), (Guid?)null), (copy.Id, copy.CatalogPrintId));
    }

    [Fact]
    public async Task AForgedFingerprintIsStaleAndWritesNothing()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1)], Cancellation);
        var file = File(BoltCopy(1, Later, "\"edited\""), BoltCopy(2));
        var preview = await PreviewAsync(database, file, ReplaceMode);
        var forged = new string('0', 64);
        Assert.NotEqual(forged, preview.PreviewFingerprint);
        database.ClearStatements();

        CollectionImportApplyOutcome outcome;
        IReadOnlyList<string> commands;
        using (var log = new NpgsqlCommandLog())
        {
            outcome = await ApplyAsync(database, file, ReplaceMode, forged);
            commands = log.Commands;
            Assert.NotEmpty(log.CatalogCommands);
        }

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Equal([Stored(1)], await database.CopiesAsync(Owner, Cancellation));
        // Every command the rebuild sent through Npgsql, the collection context's (the owner lock
        // and the owner's copies) and the catalog lookup's raw commands alike, is a read.
        Assert.NotEmpty(database.Statements);
        Assert.All(commands, static sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A plan reads only: a replace preview whose plan creates, updates, and deletes opens the
    /// collection context's transaction read-only, and every command it sends through Npgsql,
    /// the collection context's and the catalog lookup's raw commands alike, is a read.
    /// </summary>
    [Fact]
    public async Task APlanOnlyReads()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1), Stored(2)], Cancellation);
        database.ClearStatements();

        GrimoireBackupImportPlan preview;
        IReadOnlyList<string> commands;
        using (var log = new NpgsqlCommandLog())
        {
            preview = await PreviewAsync(database, File(BoltCopy(1, Later, "\"edited\""), BoltCopy(3)), ReplaceMode);
            commands = log.Commands;
            Assert.NotEmpty(log.CatalogCommands);
        }

        Assert.Equal((1, 1, 1), (preview.Backup.Totals.CopiesToCreate, preview.Backup.Totals.CopiesToUpdate, preview.Backup.Totals.CopiesToDelete));
        Assert.Equal([Stored(1), Stored(2)], await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal("SET TRANSACTION READ ONLY", database.Statements[0].Trim());
        Assert.All(
            commands.Where(static sql => sql.Trim() != "SET TRANSACTION READ ONLY"),
            static sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnIncompleteRebuildIsIncompleteAndAStaleOneIsStaleFirst()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1)], Cancellation);
        var file = File(BoltCopy(2), Copy(("id", Quoted(Id(3))), ("game", "\"chess\"")));
        var preview = await PreviewAsync(database, file, ReplaceMode);
        Assert.False(preview.Complete);
        Assert.Equal(Codes.RowErrorsBlockReplace, preview.Backup.FileIssue!.Code);

        var stale = await ApplyAsync(database, file, ReplaceMode, new string('a', 64));
        var incomplete = await ApplyAsync(database, file, ReplaceMode, preview.PreviewFingerprint);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), stale);
        var plan = Assert.IsType<GrimoireBackupImportPlan>(Assert.IsType<CollectionImportApplyOutcome.Incomplete>(incomplete).Plan);
        Assert.Equal(preview.PreviewFingerprint, plan.PreviewFingerprint);
        Assert.Equal([Stored(1)], await database.CopiesAsync(Owner, Cancellation));
        var refusals = database.Catalog.Logs.Entries.Where(static entry => entry.EventId.Id == 1754).ToList();
        Assert.Equal(2, refusals.Count);
        Assert.Contains("outcome=incomplete mode=replace reason=incomplete", refusals[1].Message, StringComparison.Ordinal);
    }

    // Retries, faults, and observers.

    [Fact]
    public async Task ADeadlockRetriesTheWholeApplyOnceUnderTheBackupKind()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.Deadlock());

        var outcome = await PreviewAndApplyAsync(database, File(BoltCopy(1)), MergeMode);

        Assert.Equal(new GrimoireBackupImportApplied(1, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        Assert.Single(await database.CopiesAsync(Owner, Cancellation));
        var retried = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713);
        Assert.Contains("kind=backup attempt=1 reason=deadlock", retried.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecondDeadlockIsAConflictAndWritesNothing()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.Deadlock());
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 2, ScriptedFaults.Deadlock());

        var outcome = await PreviewAndApplyAsync(database, File(BoltCopy(1)), MergeMode);

        Assert.IsType<CollectionImportApplyOutcome.Conflict>(outcome);
        Assert.Empty(await database.CopiesAsync(Owner, Cancellation));
        var exhausted = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1714);
        Assert.Contains("kind=backup", exhausted.Message, StringComparison.Ordinal);
    }

    /// <summary>A fault after the deletes, updates, and inserts rolls the whole apply back.</summary>
    [Fact]
    public async Task AFaultAfterTheWritesRollsEverythingBack()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        await database.InsertAsync(Owner, [Stored(1), Stored(2)], Cancellation);
        var before = await database.CopiesAsync(Owner, Cancellation);
        var file = File(BoltCopy(1, Later, "\"edited\""), BoltCopy(3));
        var preview = await PreviewAsync(database, file, ReplaceMode);
        Assert.Equal((1, 1, 1), (preview.Backup.Totals.CopiesToCreate, preview.Backup.Totals.CopiesToUpdate, preview.Backup.Totals.CopiesToDelete));
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, new PostgresException("fault", "ERROR", "ERROR", "XX000"));

        await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(database, file, ReplaceMode, preview.PreviewFingerprint));

        Assert.Equal(before, await database.CopiesAsync(Owner, Cancellation));
        Assert.Empty(observer.Calls);
        Assert.Equal(0, database.EventCount(1753));
    }

    [Fact]
    public async Task ObserversHearOneUpdateWhenACopyChanged()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        await database.InsertAsync(Owner, [Stored(1), Stored(2)], Cancellation);

        var outcome = await PreviewAndApplyAsync(database, File(BoltCopy(1, Later, "\"edited\""), BoltCopy(3)), ReplaceMode);

        Assert.Equal(new GrimoireBackupImportApplied(1, 1, 1, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        Assert.Equal([(Owner, CollectionMutationKind.Update)], observer.Calls);
        var applied = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1753);
        Assert.Contains(
            "mode=replace account=none ids=file copiesCreated=1 copiesUpdated=1 copiesDeleted=1 copiesUnchanged=0 copiesKeptNewer=0 copiesSkipped=0",
            applied.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    /// An apply whose rows are all unchanged, kept newer, or skipped writes nothing, ends as done
    /// without committing, tells no observer, and still logs <c>1753</c> with its counts.
    /// </summary>
    [Fact]
    public async Task AnApplyWithNothingToWriteEndsDoneAndTellsNoObserver()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        await database.InsertAsync(Owner, [Stored(1), Stored(2) with { UpdatedAt = Later }], Cancellation);
        var before = await database.CopiesAsync(Owner, Cancellation);
        var file = File(BoltCopy(1), BoltCopy(2), Copy(("id", Quoted(Id(3))), ("game", "\"chess\"")));
        var preview = await PreviewAsync(database, file, MergeMode);
        database.ClearStatements();

        var outcome = await ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint);

        var result = Assert.IsType<GrimoireBackupImportApplied>(Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        Assert.Equal(new GrimoireBackupImportApplied(0, 0, 0, 1, 1, 1), result);
        Assert.False(result.Changed);
        Assert.Equal(before, await database.CopiesAsync(Owner, Cancellation));
        Assert.Empty(observer.Calls);
        Assert.All(database.Statements, static sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));
        var applied = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1753);
        Assert.Contains("copiesCreated=0 copiesUpdated=0 copiesDeleted=0 copiesUnchanged=1 copiesKeptNewer=1 copiesSkipped=1", applied.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A merge or a replace that updates a stored copy to a row whose <c>inserted_at</c> equals
    /// its <c>updated_at</c> stores exactly the row's two timestamps, so the two stay equal: a
    /// merge to a newer row, and a replace to a row older than the stored copy.
    /// </summary>
    [Theory]
    [InlineData(MergeMode, "2026-06-03T07:20:45Z")]
    [InlineData(ReplaceMode, "2026-05-20T16:05:09Z")]
    public async Task AnUpdateToARowWithEqualTimestampsStoresThemEqual(string mode, string timestamp)
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1) with { UpdatedAt = Later }], Cancellation);
        var file = File(Copy(
            ("id", Quoted(Id(1))),
            ("game", "\"mtg\""),
            ("name", "\"Lightning Bolt\""),
            ("set_code", "\"STA\""),
            ("collector_number", "\"105\""),
            ("catalog_print_id", Quoted(IdText(Bolt))),
            ("notes", "\"restored\""),
            ("inserted_at", Quoted(timestamp)),
            ("updated_at", Quoted(timestamp))));

        var outcome = await PreviewAndApplyAsync(database, file, mode);

        Assert.Equal(new GrimoireBackupImportApplied(0, 1, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        var instant = CollectionBackupStates.Instant(timestamp);
        var copy = Assert.Single(await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal(Stored(1) with { Notes = "restored", InsertedAt = instant, UpdatedAt = instant }, copy);
        Assert.Equal(copy.InsertedAt, copy.UpdatedAt);
    }

    // Values.

    /// <summary>
    /// Restored copies are valued as stored: one whose print the catalog lacks, one with no
    /// print, and one of finish <c>unknown</c> on a priced print.
    /// </summary>
    [Fact]
    public async Task RestoredCopiesAreValuedAsStored()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var absent = Guid.Parse("0f0f0f0f-0000-4000-8000-00000000000f");

        await PreviewAndApplyAsync(
            database,
            File(
                BoltCopy(1).Replace(IdText(Bolt), IdText(absent), StringComparison.Ordinal),
                Copy(("id", Quoted(Id(2))), ("game", "\"mtg\""), ("name", "\"Homemade Proxy\"")),
                BoltCopy(3).Replace("\"nonfoil\"", "\"unknown\"", StringComparison.Ordinal)),
            MergeMode);

        var list = await database.Reads().ListAsync(Owner, CollectionSort.NameIdentity, DisplayLocales.EnglishUnitedStates, Cancellation);
        Assert.Equal(
            [
                ("Homemade Proxy", (Guid?)null, CollectionValuationStatus.MissingPrice),
                ("Lightning Bolt", null, CollectionValuationStatus.MissingPrice),
                ("Lightning Bolt", Bolt, CollectionValuationStatus.MissingFinish)
            ],
            list.Cards
                .Select(static card => (card.Name, card.CatalogPrintId, card.ValuationStatus))
                .OrderBy(static card => card.Name, StringComparer.Ordinal)
                .ThenBy(static card => card.CatalogPrintId.HasValue));
    }

    // Copy ids across owners.

    /// <summary>
    /// A third account holding the row id of a file that names no account, or the owner's own
    /// account, makes the apply write the copy under a fresh version 4 id and answer the counts
    /// it answers with no third account; the third account's copies stay exactly as they were,
    /// and a repeat merge creates the copy once more.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARowIdAnotherAccountHoldsIsWrittenUnderAFreshId(bool ownersMarker)
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var third = await database.AddOwnerAsync(Cancellation);
        await database.InsertAsync(third, [Stored(1) with { Notes = "the third account's" }], Cancellation);
        var thirdBefore = await database.CopiesAsync(third, Cancellation);
        var file = ownersMarker ? FileWithAccount(Quoted(OwnerMarker), "1", BoltCopy(1)) : File(BoltCopy(1));
        var row = Guid.Parse(Id(1));

        var first = await PreviewAndApplyAsync(database, file, MergeMode);
        var repeat = await PreviewAsync(database, file, MergeMode);
        var second = await ApplyAsync(database, file, MergeMode, repeat.PreviewFingerprint);

        Assert.Equal(new GrimoireBackupImportApplied(1, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(first).Result);
        Assert.Equal((CollectionBackupTokens.Create, (Guid?)row), (Assert.Single(repeat.Backup.Rows).Action, repeat.Backup.Rows[0].RestoredCopyId));
        Assert.Equal(new GrimoireBackupImportApplied(1, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(second).Result);
        var owners = await database.CopiesAsync(Owner, Cancellation);
        Assert.Equal(2, owners.Count);
        Assert.All(owners, copy =>
        {
            Assert.NotEqual(row, copy.Id);
            Assert.Equal(4, copy.Id.Version);
            Assert.Equal(Stored(1), copy with { Id = row });
        });
        Assert.Equal(thirdBefore, await database.CopiesAsync(third, Cancellation));
    }

    /// <summary>
    /// Merging 100 copies of the other owner's export (its marker, the other owner holding
    /// every id) creates 100 copies under fresh ids and leaves the other owner untouched; merging
    /// again creates 100 more.
    /// </summary>
    [Fact]
    public async Task MergingAnotherAccountsExportCreatesEveryCopyUnderAFreshIdEachTime()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var others = Enumerable.Range(1, 100).Select(static n => Stored(n)).ToList();
        await database.InsertAsync(CollectionBackupDatabase.OtherOwner, others, Cancellation);
        var otherBefore = await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation);
        var file = FileWithAccount(Quoted(OtherMarker), "1", [.. Enumerable.Range(1, 100).Select(static n => BoltCopy(n))]);

        var first = await PreviewAndApplyAsync(database, file, MergeMode);
        var afterFirst = await database.CopiesAsync(Owner, Cancellation);
        var second = await PreviewAndApplyAsync(database, file, MergeMode);

        Assert.Equal(new GrimoireBackupImportApplied(100, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(first).Result);
        AssertFresh(others, afterFirst);
        Assert.Equal(new GrimoireBackupImportApplied(100, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(second).Result);
        Assert.Equal(200, (await database.CopiesAsync(Owner, Cancellation)).Count);
        Assert.Equal(otherBefore, await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation));
    }

    /// <summary>
    /// A file that names no account, previewed with <c>noAccountIds</c> <c>use</c> and applied
    /// with <c>new</c> and that preview's fingerprint, is stale and writes nothing; applied with
    /// <c>new</c> and its own fingerprint, it writes every copy under a fresh id, the owner's
    /// copies under the same ids included.
    /// </summary>
    [Fact]
    public async Task TheNoAccountIdsChoiceIsPartOfThePreviewAndNewWritesEveryCopyUnderAFreshId()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var held = Enumerable.Range(1, 3).Select(static n => Stored(n)).ToList();
        await database.InsertAsync(Owner, held, Cancellation);
        var file = File([.. Enumerable.Range(1, 3).Select(static n => BoltCopy(n))]);
        var use = await PreviewAsync(database, file, MergeMode, CollectionImportPlanInput.UseIds);
        Assert.Equal(3, use.Backup.Totals.CopiesUnchanged);
        database.ClearStatements();

        var stale = await ApplyAsync(database, file, MergeMode, use.PreviewFingerprint, CollectionImportPlanInput.NewIds);

        Assert.IsType<CollectionImportApplyOutcome.Stale>(stale);
        Assert.Equal(held, await database.CopiesAsync(Owner, Cancellation));
        Assert.All(database.Statements, static sql => Assert.StartsWith("SELECT", sql.TrimStart(), StringComparison.OrdinalIgnoreCase));

        var asNew = await PreviewAsync(database, file, MergeMode, CollectionImportPlanInput.NewIds);
        var outcome = await ApplyAsync(database, file, MergeMode, asNew.PreviewFingerprint, CollectionImportPlanInput.NewIds);

        Assert.Equal(CollectionBackupAccountMatch.None, asNew.Backup.Account);
        Assert.Equal(new GrimoireBackupImportApplied(3, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        var after = await database.CopiesAsync(Owner, Cancellation);
        Assert.Equal(6, after.Count);
        Assert.Equal(held, after.Where(copy => held.Any(stored => stored.Id == copy.Id)));
        AssertFresh(held, [.. after.Where(copy => held.All(stored => stored.Id != copy.Id))]);
    }

    /// <summary>
    /// Replacing with the other owner's export deletes every copy the owner held, one whose id
    /// equals a row's included, and creates 100 under fresh ids; every statement on
    /// <c>public.cards</c> carries the owner.
    /// </summary>
    [Fact]
    public async Task ReplacingWithAnotherAccountsExportDeletesEveryCopyOfTheOwner()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var others = Enumerable.Range(1, 100).Select(static n => Stored(n)).ToList();
        await database.InsertAsync(CollectionBackupDatabase.OtherOwner, others, Cancellation);
        var otherBefore = await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation);
        var file = FileWithAccount(Quoted(OtherMarker), "1", [.. Enumerable.Range(1, 100).Select(static n => BoltCopy(n))]);
        await database.InsertAsync(Owner, [Stored(101), Stored(102) with { Notes = "kept apart" }], Cancellation);
        var preview = await PreviewAsync(database, file, ReplaceMode);
        database.ClearStatements();

        var outcome = await ApplyAsync(database, file, ReplaceMode, preview.PreviewFingerprint);

        Assert.Equal(new GrimoireBackupImportApplied(100, 0, 2, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        AssertFresh(others, await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal(otherBefore, await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation));
        var cards = database.Statements.Where(static sql => sql.Contains("public.cards", StringComparison.Ordinal)).ToList();
        Assert.Contains(cards, static sql => sql.TrimStart().StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Contains(cards, static sql => sql.TrimStart().StartsWith("INSERT", StringComparison.Ordinal));
        Assert.All(cards, static sql => Assert.Contains("@owner", sql, StringComparison.Ordinal));
    }

    /// <summary>
    /// A replace whose file holds a row id the owner also holds deletes that copy too when the
    /// file names another account.
    /// </summary>
    [Fact]
    public async Task ReplacingWithAnotherAccountsFileDeletesTheOwnersCopyUnderARowsId()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1)], Cancellation);

        var outcome = await PreviewAndApplyAsync(database, FileWithAccount(Quoted(OtherMarker), "1", BoltCopy(1)), ReplaceMode);

        Assert.Equal(new GrimoireBackupImportApplied(1, 0, 1, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        var copy = Assert.Single(await database.CopiesAsync(Owner, Cancellation));
        Assert.NotEqual(Guid.Parse(Id(1)), copy.Id);
        Assert.Equal(Stored(1), copy with { Id = Guid.Parse(Id(1)) });
    }

    /// <summary>
    /// Each insert batch goes in id order, the file's rows and each later batch of fresh ids
    /// alike, so two applies inserting the same ids at once take their row locks in
    /// one order and cannot deadlock on each other.
    /// </summary>
    [Fact]
    public async Task EachInsertBatchGoesInIdOrder()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        int[] numbers = [5, 3, 1, 4, 2];
        await database.InsertAsync(CollectionBackupDatabase.OtherOwner, [.. numbers.Select(static n => Stored(n))], Cancellation);
        var file = File([.. numbers.Select(static n => BoltCopy(n))]);
        var preview = await PreviewAsync(database, file, MergeMode);
        database.ClearStatements();

        var outcome = await ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint);

        Assert.Equal(new GrimoireBackupImportApplied(5, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        var batches = database.InsertedIdBatches;
        Assert.Equal(2, batches.Count);
        Assert.Equal(numbers.Select(static n => Guid.Parse(Id(n))).Order(IdOrder), batches[0]);
        Assert.Equal(batches[1].Order(IdOrder), batches[1]);
        Assert.Equal(5, batches[1].Length);
        Assert.All(batches[1], id => Assert.DoesNotContain(id, batches[0]));
    }

    /// <summary>
    /// The insert batches together go in id order: a file whose rows run from the highest id to
    /// the lowest fills its first batch of 1,000 with the lowest ids, so the lock order holds
    /// across batches as well as within each.
    /// </summary>
    [Fact]
    public async Task TheInsertBatchesTogetherGoInIdOrder()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var numbers = Enumerable.Range(1, 1_500).Reverse().ToList();
        var file = File([.. numbers.Select(static n => BoltCopy(n))]);
        var preview = await PreviewAsync(database, file, MergeMode);
        database.ClearStatements();

        var outcome = await ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint);

        Assert.Equal(new GrimoireBackupImportApplied(1_500, 0, 0, 0, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        var batches = database.InsertedIdBatches;
        Assert.Equal([1_000, 500], batches.Select(static batch => batch.Length));
        Assert.Equal(numbers.Select(static n => Guid.Parse(Id(n))).Order(IdOrder), batches.SelectMany(static batch => batch));
    }

    /// <summary>
    /// The retry bound: when an insert skips a row under its id and under each of its three fresh
    /// ids, the apply throws and rolls back, writing nothing, not even the file's other row. The
    /// other owner holds the row's id; a test-only trigger then skips every insert of that row, as
    /// <c>ON CONFLICT DO NOTHING</c> skips a row whose id another account holds, so the provider's
    /// own fresh ids meet the same answer without any seam in it.
    /// </summary>
    [Fact]
    public async Task ARowSkippedUnderItsIdAndThreeFreshIdsFailsTheApplyAndWritesNothing()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(CollectionBackupDatabase.OtherOwner, [Stored(1)], Cancellation);
        var otherBefore = await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation);
        await database.Fixture.ExecuteMigratorAsync(
            $"""
            CREATE FUNCTION public.cards_skip_unplaceable() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.user_id = '{Owner}' AND NEW.notes = 'unplaceable' THEN
                    RETURN NULL;
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER cards_skip_unplaceable BEFORE INSERT ON public.cards FOR EACH ROW EXECUTE FUNCTION public.cards_skip_unplaceable();
            """,
            Cancellation);
        var file = File(BoltCopy(1, notes: "\"unplaceable\""), BoltCopy(2));
        var preview = await PreviewAsync(database, file, MergeMode);
        Assert.Equal(2, preview.Backup.Totals.CopiesToCreate);
        database.ClearStatements();

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(database, file, MergeMode, preview.PreviewFingerprint));

        Assert.Equal("No id could be found for a restored copy.", failure.Message);
        Assert.Empty(await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal(otherBefore, await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation));
        var batches = database.InsertedIdBatches;
        Assert.Equal(4, batches.Count);
        Assert.Equal([Guid.Parse(Id(1)), Guid.Parse(Id(2))], batches[0]);
        var fresh = batches.Skip(1).Select(static batch => Assert.Single(batch)).ToList();
        Assert.Equal(3, fresh.Distinct().Count());
        Assert.All(fresh, static id =>
        {
            Assert.Equal(4, id.Version);
            Assert.NotEqual(Guid.Parse(Id(1)), id);
        });
        Assert.Equal(0, database.EventCount(1753));
    }

    // Replace and the owner predicate.

    [Fact]
    public async Task ReplaceDeletesExactlyTheCopiesTheFileLacks()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [.. Enumerable.Range(1, 5).Select(static n => Stored(n))], Cancellation);
        await database.InsertAsync(CollectionBackupDatabase.OtherOwner, [Stored(6), Stored(7)], Cancellation);
        var otherBefore = await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation);

        var outcome = await PreviewAndApplyAsync(database, File(BoltCopy(2), BoltCopy(4)), ReplaceMode);

        Assert.Equal(new GrimoireBackupImportApplied(0, 0, 3, 2, 0, 0), Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome).Result);
        Assert.Equal([Stored(2), Stored(4)], await database.CopiesAsync(Owner, Cancellation));
        Assert.Equal(otherBefore, await database.CopiesAsync(CollectionBackupDatabase.OtherOwner, Cancellation));
    }

    /// <summary>
    /// Every statement the backup preview and apply run on <c>public.cards</c> (the owner read,
    /// the delete, the update, and the insert) carries the owner parameter.
    /// </summary>
    [Fact]
    public async Task EveryCardsStatementCarriesTheOwner()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        await database.InsertAsync(Owner, [Stored(1), Stored(2)], Cancellation);
        database.ClearStatements();

        await PreviewAndApplyAsync(database, File(BoltCopy(1, Later, "\"edited\""), BoltCopy(3)), ReplaceMode);

        var cards = database.Statements.Where(static sql => sql.Contains("public.cards", StringComparison.Ordinal)).ToList();
        Assert.Contains(cards, static sql => sql.TrimStart().StartsWith("DELETE", StringComparison.Ordinal));
        Assert.Contains(cards, static sql => sql.TrimStart().StartsWith("UPDATE", StringComparison.Ordinal));
        Assert.Contains(cards, static sql => sql.TrimStart().StartsWith("INSERT", StringComparison.Ordinal));
        Assert.All(cards, static sql => Assert.Contains("@owner", sql, StringComparison.Ordinal));
        Assert.All(
            cards.Where(static sql => !sql.TrimStart().StartsWith("INSERT", StringComparison.Ordinal)),
            static sql => Assert.Contains("user_id = @owner", sql, StringComparison.Ordinal));
    }

    /// <summary>The ManaBox CSV apply only adds copies: it issues no <c>UPDATE public.cards</c>.</summary>
    [Fact]
    public async Task AManaBoxCsvApplyIssuesNoCardsUpdate()
    {
        await using var database = await CollectionBackupDatabase.CreateAsync(fixture, Cancellation);
        var (pipeline, _) = database.Imports();
        var provider = new ManaBoxCsvImportProvider(
            new CollectionImportPreviewBuilder(new CollectionImportResolver(database.Catalog.Services.GetRequiredService<ICatalogPrintLookup>())),
            database.Logger<ManaBoxCsvImportProvider>());
        var file = Encoding.UTF8.GetBytes(
            "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
            "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added\n" +
            $"Lightning Bolt,STA,Mystical Archive,105,normal,rare,2,1,{Bolt},1.00,false,false,false,near_mint,en,false,USD,2026-11-30T18:00:00Z\n");
        var preview = await pipeline.PreviewAsync(provider, file, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, Owner, Cancellation);
        database.ClearStatements();

        var outcome = await pipeline.ApplyAsync(provider, file, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, preview.PreviewFingerprint, Owner, Transport, Cancellation);

        Assert.IsType<CollectionImportApplyOutcome.Applied>(outcome);
        Assert.Equal(2, (await database.CopiesAsync(Owner, Cancellation)).Count);
        Assert.Contains(database.Statements, static sql => sql.TrimStart().StartsWith("INSERT INTO public.cards", StringComparison.Ordinal));
        Assert.DoesNotContain(database.Statements, static sql => sql.Contains("UPDATE public.cards", StringComparison.OrdinalIgnoreCase));
    }

    // The owner's copies are the given copies under fresh version 4 ids, none of them a given id.
    private static void AssertFresh(List<CollectionBackupCopy> expected, IReadOnlyList<CollectionBackupCopy> actual)
    {
        var given = expected.Select(static copy => copy.Id).ToHashSet();
        Assert.Equal(expected.Count, actual.Count);
        Assert.All(actual, copy =>
        {
            Assert.DoesNotContain(copy.Id, given);
            Assert.Equal(4, copy.Id.Version);
        });
        Assert.Equal(
            expected.Select(static copy => copy with { Id = Guid.Empty }).OrderBy(static copy => copy.ToString(), StringComparer.Ordinal),
            actual.Select(static copy => copy with { Id = Guid.Empty }).OrderBy(static copy => copy.ToString(), StringComparer.Ordinal));
    }

    private static CollectionBackupCopy Stored(int number) =>
        new(Guid.Parse(Id(number)), "mtg", "Lightning Bolt", "STA", "105", Bolt, "nonfoil", "near_mint", null, Time, Time);

    /// <summary>A Bolt copy of id <see cref="CollectionBackupTestFiles.Id"/>(<paramref name="number"/>), as <see cref="Stored"/> writes it unless overridden.</summary>
    private static string BoltCopy(int number, DateTime? updatedAt = null, string notes = "null") =>
        Copy(
            ("id", Quoted(Id(number))),
            ("game", "\"mtg\""),
            ("name", "\"Lightning Bolt\""),
            ("set_code", "\"STA\""),
            ("collector_number", "\"105\""),
            ("catalog_print_id", Quoted(IdText(Bolt))),
            ("notes", notes),
            ("updated_at", Quoted(FormatTimestamp(updatedAt ?? Time))));

    private static IEnumerable<JsonObject> CatalogWithout(Guid print) =>
        CollectionBackupDatabase.CatalogCards().Where(card => card["id"]!.GetValue<string>() != print.ToString());

    private static async Task<GrimoireBackupImportPlan> PreviewAsync(
        CollectionBackupDatabase database,
        byte[] file,
        string mode,
        string noAccountIds = CollectionImportPlanInput.UseIds)
    {
        var (pipeline, provider) = database.Imports();
        return Assert.IsType<GrimoireBackupImportPlan>(await pipeline.PreviewAsync(provider, file, mode, noAccountIds, Owner, Cancellation));
    }

    private static Task<CollectionImportApplyOutcome> ApplyAsync(
        CollectionBackupDatabase database,
        byte[] file,
        string mode,
        string previewFingerprint,
        string noAccountIds = CollectionImportPlanInput.UseIds)
    {
        var (pipeline, provider) = database.Imports();
        return pipeline.ApplyAsync(provider, file, mode, noAccountIds, previewFingerprint, Owner, Transport, Cancellation);
    }

    private static async Task<CollectionImportApplyOutcome> PreviewAndApplyAsync(CollectionBackupDatabase database, byte[] file, string mode) =>
        await ApplyAsync(database, file, mode, (await PreviewAsync(database, file, mode)).PreviewFingerprint);
}
