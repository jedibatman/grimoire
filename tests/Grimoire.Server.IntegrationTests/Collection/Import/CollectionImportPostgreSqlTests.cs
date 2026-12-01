using System.Diagnostics;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The collection import service against PostgreSQL 16 (design Decisions 6 and 13): a preview
/// writes nothing; an apply adds one row per copy that joins matching groups, notifies
/// observers once, and logs 1731; a forged or outdated preview, a catalog replacement or
/// rename, and a print removed before the hold answer stale before anything is written; an
/// incomplete rebuild answers incomplete; a deadlock retries once; and the copies insert in
/// batches of 1,000.
/// </summary>
[Collection(CollectionDomainPostgreSqlTestGroup.Name)]
public sealed class CollectionImportPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Transport = DiagnosticEvents.CollectionBrowserTransport;

    private const string Header =
        "Name,Set code,Set name,Collector number,Foil,Rarity,Quantity,ManaBox ID,Scryfall ID,Purchase price," +
        "Misprint,Altered,Signed,Condition,Language,Proxy,Purchase price currency,Added";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task APreviewListsEveryRecordAndLeavesTheCollectionUnchanged()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.InsertCopiesAsync(owner, 2, Cancellation);
        var before = await database.CopiesAsync(Cancellation, owner);

        var preview = await Imports(database).PreviewAsync(
            File(
                Line("Lightning Bolt", "LDG", "161", "normal", 2, P1.ToString()),
                Line("Lightning Bolt", "ldg", "#162", "normal", 1),
                Line("Lightning Bolt", "LDG", "162", "foil", 1)),
            Cancellation);

        Assert.True(preview.Complete);
        Assert.Equal(new CollectionImportTotals(3, 2, 1, 3, 2), preview.Totals);
        Assert.Equal(
            ["2:Importable:" + P1, "3:Importable:" + P2, "4:Skipped:" + P2],
            preview.Rows.Select(static row => $"{row.LineNumber}:{row.Status}:{row.Print?.Id}"));
        Assert.Equal(["4:finish_unavailable"], preview.Issues.Select(static issue => $"{issue.LineNumber}:{issue.Code}"));
        Assert.Equal(before, await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(1, database.EventCount(1730));
    }

    [Fact]
    public async Task AnApplyAddsOneRowPerCopyThatJoinsTheMatchingGroupAndNotifiesOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var observer = new RecordingObserver();
        database.Observers.Add(observer);
        var owner = await database.AddOwnerAsync(Cancellation);
        await database.Mutations().CreateAsync(
            owner,
            Json($$"""{"catalog_print_id":"{{P1}}","quantity":2,"finish":"nonfoil"}"""),
            Transport,
            DisplayLocales.EnglishUnitedStates,
            Cancellation);
        observer.Calls.Clear();
        var file = File(
            Line("Lightning Bolt", "LDG", "161", "normal", 3, P1.ToString()),
            Line("Lightning Bolt", "LDG", "161", "foil", 1, P1.ToString(), "excellent"),
            Line("Nothing", "ZZZ", "1", "normal", 1));

        var outcome = await ApplyAsync(database, owner, file);

        Assert.Equal(new CollectionImportApplyOutcome.Applied(4, 2, 1), outcome);
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(6, copies.Count);
        Assert.All(copies, static copy => Assert.Equal(
            ("mtg", 1, (string?)null, (Guid?)P1),
            (copy.Game, copy.Quantity, copy.Notes, copy.CatalogPrintId)));
        Assert.Equal(
            ["foil|light_played|1", "nonfoil|near_mint|5"],
            copies
                .GroupBy(static copy => (copy.Name, copy.SetCode, copy.CollectorNumber, copy.Finish, copy.Condition))
                .Select(static group => $"{group.Key.Finish}|{group.Key.Condition}|{group.Count()}")
                .Order(StringComparer.Ordinal));
        Assert.Equal([(owner, CollectionMutationKind.Create)], observer.Calls);
        Assert.Equal(1, database.EventCount(1731));
        Assert.Equal(1, database.EventCount(1710));
    }

    [Fact]
    public async Task ApplyingTheSameFileTwiceAddsItsCopiesTwice()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Lightning Bolt", "LDG", "162", "normal", 2));

        Assert.IsType<CollectionImportApplyOutcome.Applied>(await ApplyAsync(database, owner, file));
        Assert.IsType<CollectionImportApplyOutcome.Applied>(await ApplyAsync(database, owner, file));

        Assert.Equal(4, (await database.CopiesAsync(Cancellation, owner)).Count);
    }

    [Fact]
    public async Task AForgedFingerprintIsStaleAndWritesNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var text = Text(Line("Lightning Bolt", "LDG", "162", "normal", 2));

        var outcome = await Imports(database).ApplyAsync(owner, text, new string('0', 64), Transport, Cancellation);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        var refused = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1732);
        Assert.Contains("outcome=stale reason=preview_fingerprint rowsRead=1 importableRows=1", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnIncompleteRebuildAnswersIncompleteWithThePreview()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Nothing", "ZZZ", "1", "normal", 1));
        var preview = await Imports(database).PreviewAsync(file, Cancellation);

        var outcome = await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);

        var incomplete = Assert.IsType<CollectionImportApplyOutcome.Incomplete>(outcome);
        Assert.Equal(preview.Fingerprint, incomplete.Preview.Fingerprint);
        Assert.Equal(CollectionImportIssues.NoImportableRows, incomplete.Preview.Issues[0].Code);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(1, database.EventCount(1732));
    }

    [Fact]
    public async Task AFileLevelProblemWithAForgedFingerprintIsStaleBeforeIncomplete()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);

        var outcome = await Imports(database).ApplyAsync(owner, "Not,A,ManaBox\nheader,only,here\n", new string('0', 64), Transport, Cancellation);

        Assert.IsType<CollectionImportApplyOutcome.Stale>(outcome);
    }

    [Fact]
    public async Task ACatalogReplacementBetweenPreviewAndApplyIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var preview = await Imports(database).PreviewAsync(File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString())), Cancellation);

        await database.ReplaceCatalogAsync(Cancellation, PrintA2, PrintB3);
        var outcome = await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);

        Assert.IsType<CollectionImportApplyOutcome.Stale>(outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task ARenameOfAResolvedPrintBetweenPreviewAndApplyIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var preview = await Imports(database).PreviewAsync(File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString())), Cancellation);

        var renamed = PrintA1;
        renamed["name"] = "Lightning Bolt (Renamed)";
        await database.ReplaceCatalogAsync(Cancellation, renamed, PrintA2, PrintB3);
        var outcome = await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task APrintRemovedBetweenResolutionAndTheHoldIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var preview = await Imports(database).PreviewAsync(File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString())), Cancellation);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var apply = Background(() => Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation));
        await gate.WaitReachedAsync(Cancellation);
        await database.ReplaceCatalogAsync(Cancellation, PrintA2, PrintB3);
        gate.Open();

        Assert.Equal(new CollectionImportApplyOutcome.Stale("catalog_reference"), await apply);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task APrintForeignKeyFailureIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.ForeignKey("cards_catalog_print_id_fkey"));

        var outcome = await ApplyAsync(database, owner, File(Line("Lightning Bolt", "LDG", "162", "normal", 2)));

        Assert.Equal(new CollectionImportApplyOutcome.Stale("catalog_reference"), outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task ADeadlockRetriesTheWholeApplyOnce()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.Deadlock());

        var outcome = await ApplyAsync(database, owner, File(Line("Lightning Bolt", "LDG", "162", "normal", 2)));

        Assert.Equal(new CollectionImportApplyOutcome.Applied(2, 1, 0), outcome);
        Assert.Equal(2, (await database.CopiesAsync(Cancellation, owner)).Count);
        var retried = Assert.Single(database.Catalog.Logs.Entries, static entry => entry.EventId.Id == 1713);
        Assert.Contains("kind=import attempt=1 reason=deadlock", retried.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ASecondDeadlockIsAConflictAndWritesNothing()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 1, ScriptedFaults.Deadlock());
        database.Faults.Throw(CollectionFaultPoint.AfterInsert, 2, ScriptedFaults.Deadlock());

        var outcome = await ApplyAsync(database, owner, File(Line("Lightning Bolt", "LDG", "162", "normal", 2)));

        Assert.IsType<CollectionImportApplyOutcome.Conflict>(outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(1, database.EventCount(1714));
    }

    /// <summary>
    /// The largest import (10,000 records, 25,000 copies) inserts in 25 statements of 1,000
    /// rows; the collection side of the apply is otherwise the owner lock alone. The timings
    /// are written to the test output for the change's evidence.
    /// </summary>
    [Fact]
    public async Task TheLargestImportInsertsInBatchesOfOneThousand()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var lines = Enumerable.Range(0, 10_000).Select(static index => (index % 3) switch
        {
            0 => Line("Lightning Bolt", "LDG", "161", "normal", index % 2 == 0 ? 3 : 2, P1.ToString()),
            1 => Line("Lightning Bolt", "LDG", "161", "foil", index % 2 == 0 ? 3 : 2),
            _ => Line("Lightning Bolt", "LDG", "162", "normal", index % 2 == 0 ? 3 : 2)
        }).ToArray();
        var file = File(lines);

        var previewTimer = Stopwatch.StartNew();
        var preview = await Imports(database).PreviewAsync(file, Cancellation);
        previewTimer.Stop();
        Assert.True(preview.Complete);
        Assert.Equal(25_000, preview.Totals.CopiesToAdd);

        database.ClearStatements();
        var applyTimer = Stopwatch.StartNew();
        var outcome = await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);
        applyTimer.Stop();

        Assert.Equal(new CollectionImportApplyOutcome.Applied(25_000, 3, 0), outcome);
        Assert.Equal(25_000, (await database.CopiesAsync(Cancellation, owner)).Count);
        // The collection statements: the owner lock and 25 inserts. The catalog's two lookups and
        // one hold run on the same transaction outside the recorder; slice A bounds them.
        Assert.Equal(26, database.Statements.Count);
        Assert.Contains("pg_advisory_xact_lock", database.Statements[0], StringComparison.Ordinal);
        Assert.All(database.Statements.Skip(1), static sql => Assert.StartsWith("INSERT INTO public.cards", sql.TrimStart(), StringComparison.Ordinal));
        TestContext.Current.TestOutputHelper?.WriteLine(
            $"10,000 records, 25,000 copies: preview {previewTimer.ElapsedMilliseconds} ms, apply {applyTimer.ElapsedMilliseconds} ms");
    }

    [Fact]
    public async Task ImportEventsCarryNoCardContentOrIdentifier()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Lightning Bolt", "LDG", "161", "normal", 2, P1.ToString()), Line("Counterspell", "ZZZ", "9", "normal", 1));
        var preview = await Imports(database).PreviewAsync(file, Cancellation);
        await Imports(database).ApplyAsync(owner, preview.SourceText!, new string('0', 64), Transport, Cancellation);
        await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);

        var events = database.Catalog.Logs.Entries.Where(static entry => entry.EventId.Id is >= 1730 and <= 1739).ToList();
        Assert.Equal([1730, 1732, 1731], events.Select(static entry => entry.EventId.Id));
        string[] sentinels = ["Lightning", "Counterspell", "LDG", "ldg", "ZZZ", "161", owner.ToString(), P1.ToString(), preview.SourceHash];
        Assert.All(events, entry => Assert.DoesNotContain(
            sentinels,
            sentinel => entry.SearchableText.Contains(sentinel, StringComparison.OrdinalIgnoreCase)));
        Assert.Contains("skippedCodes=print_not_found:1", events[0].Message, StringComparison.Ordinal);
        Assert.Contains("copiesAdded=2", events[2].Message, StringComparison.Ordinal);
    }

    private static CollectionImportService Imports(CollectionTestDatabase database)
    {
        var resolver = new CollectionImportResolver(database.Prints);
        return new CollectionImportService(
            database.Contexts,
            new CollectionImportPreviewBuilder(resolver),
            database.Catalog.Services.GetRequiredService<ICatalogImportResolver>(),
            database.Probe,
            new CollectionMutationNotifier(database.Observers, database.Logger<CollectionMutationNotifier>()),
            database.Faults,
            database.Catalog.Clock,
            database.Logger<CollectionImportService>());
    }

    /// <summary>Previews <paramref name="file"/>, then applies it with its own fingerprint.</summary>
    private static async Task<CollectionImportApplyOutcome> ApplyAsync(CollectionTestDatabase database, Guid owner, byte[] file)
    {
        var preview = await Imports(database).PreviewAsync(file, Cancellation);
        return await Imports(database).ApplyAsync(owner, preview.SourceText!, preview.Fingerprint, Transport, Cancellation);
    }

    private static string Line(string name, string setCode, string number, string foil, int quantity, string scryfallId = "", string condition = "near_mint") =>
        $"{name},{setCode},Ledger,{number},{foil},rare,{quantity},1,{scryfallId},1.00,false,false,false,{condition},en,false,USD,2026-11-30T18:00:00Z";

    private static string Text(params string[] lines) => string.Join('\n', [Header, .. lines]) + "\n";

    private static byte[] File(params string[] lines) => Encoding.UTF8.GetBytes(Text(lines));
}
