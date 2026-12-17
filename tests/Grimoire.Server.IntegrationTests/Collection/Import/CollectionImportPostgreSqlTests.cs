using System.Diagnostics;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Mutation;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Portability;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Collection.CollectionTestDatabase;

namespace Grimoire.Server.IntegrationTests.Collection.Import;

/// <summary>
/// The ManaBox CSV import through the import pipeline against PostgreSQL 16 (design Decisions 14
/// and 15), with today's outcomes: a preview writes nothing; an apply of the re-uploaded file
/// adds one row per copy that joins matching groups and leaves every held copy as it was, notifies observers once with the create
/// kind, and logs 1731; a forged or outdated preview, a catalog replacement or rename, and a
/// print removed before the hold answer stale before anything is written; an incomplete rebuild
/// answers incomplete; a deadlock retries once under the kind token <c>import</c>; and the copies
/// insert in batches of 1,000.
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

        var preview = await PreviewAsync(
            database,
            owner,
            File(
                Line("Lightning Bolt", "LDG", "161", "normal", 2, P1.ToString()),
                Line("Lightning Bolt", "ldg", "#162", "normal", 1),
                Line("Lightning Bolt", "LDG", "162", "foil", 1)));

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

        Assert.Equal(new CollectionImportApplyOutcome.Applied(new ManaBoxCsvImportApplied(4, 2, 1)), outcome);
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

    /// <summary>
    /// A record that matches a held copy's print, finish, and condition while the held copy has
    /// other notes adds the record's copies and leaves the held copy exactly as it was, every
    /// column and both timestamps included.
    /// </summary>
    [Fact]
    public async Task AnApplyLeavesAMatchingHeldCopyWithOtherNotesExactlyAsItWas()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var held = Assert.Single(await database.InsertCopiesAsync(
            owner,
            1,
            Cancellation,
            printId: P1,
            notes: "binder page 3",
            insertedAt: new DateTime(2026, 3, 1, 8, 15, 30)));
        await database.Catalog.ExecuteAsync(
            $"UPDATE public.cards SET updated_at = TIMESTAMP '2026-04-02 09:45:12' WHERE id = '{held}'",
            Cancellation);
        var before = await RowTextAsync(database, held);

        var outcome = await ApplyAsync(database, owner, File(Line("Lightning Bolt", "LDG", "161", "normal", 2, P1.ToString())));

        Assert.Equal(new CollectionImportApplyOutcome.Applied(new ManaBoxCsvImportApplied(2, 1, 0)), outcome);
        Assert.Equal(before, await RowTextAsync(database, held));
        var copies = await database.CopiesAsync(Cancellation, owner);
        Assert.Equal(3, copies.Count);
        Assert.All(
            copies.Where(copy => copy.Id != held),
            static copy => Assert.Equal(
                ("mtg", "Lightning Bolt", "LDG", "161", 1, "nonfoil", "near_mint", (string?)null, (Guid?)P1),
                (copy.Game, copy.Name, copy.SetCode, copy.CollectorNumber, copy.Quantity, copy.Finish, copy.Condition, copy.Notes, copy.CatalogPrintId)));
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
        var file = File(Line("Lightning Bolt", "LDG", "162", "normal", 2));

        var outcome = await ApplyAsync(database, owner, file, new string('0', 64));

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
        var preview = await PreviewAsync(database, owner, file);

        var outcome = await ApplyAsync(database, owner, file, preview.Fingerprint);

        var incomplete = Assert.IsType<CollectionImportApplyOutcome.Incomplete>(outcome);
        var rebuilt = Assert.IsType<ManaBoxCsvImportPlan>(incomplete.Plan).Preview;
        Assert.Equal(preview.Fingerprint, rebuilt.Fingerprint);
        Assert.Equal(CollectionImportIssues.NoImportableRows, rebuilt.Issues[0].Code);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
        Assert.Equal(1, database.EventCount(1732));
    }

    [Fact]
    public async Task AFileLevelProblemWithAForgedFingerprintIsStaleBeforeIncomplete()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);

        var outcome = await ApplyAsync(database, owner, Encoding.UTF8.GetBytes("Not,A,ManaBox\nheader,only,here\n"), new string('0', 64));

        Assert.IsType<CollectionImportApplyOutcome.Stale>(outcome);
    }

    [Fact]
    public async Task ACatalogReplacementBetweenPreviewAndApplyIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString()));
        var preview = await PreviewAsync(database, owner, file);

        await database.ReplaceCatalogAsync(Cancellation, PrintA2, PrintB3);
        var outcome = await ApplyAsync(database, owner, file, preview.Fingerprint);

        Assert.IsType<CollectionImportApplyOutcome.Stale>(outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task ARenameOfAResolvedPrintBetweenPreviewAndApplyIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString()));
        var preview = await PreviewAsync(database, owner, file);

        var renamed = PrintA1;
        renamed["name"] = "Lightning Bolt (Renamed)";
        await database.ReplaceCatalogAsync(Cancellation, renamed, PrintA2, PrintB3);
        var outcome = await ApplyAsync(database, owner, file, preview.Fingerprint);

        Assert.Equal(new CollectionImportApplyOutcome.Stale("preview_fingerprint"), outcome);
        Assert.Empty(await database.CopiesAsync(Cancellation, owner));
    }

    [Fact]
    public async Task APrintRemovedBetweenResolutionAndTheHoldIsStale()
    {
        await using var database = await CreateAsync(fixture, Cancellation);
        var owner = await database.AddOwnerAsync(Cancellation);
        var file = File(Line("Lightning Bolt", "LDG", "161", "normal", 1, P1.ToString()));
        var preview = await PreviewAsync(database, owner, file);
        var gate = database.Faults.Hold(CollectionFaultPoint.AfterPrintResolved);

        var apply = Background(() => ApplyAsync(database, owner, file, preview.Fingerprint));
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

        Assert.Equal(new CollectionImportApplyOutcome.Applied(new ManaBoxCsvImportApplied(2, 1, 0)), outcome);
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
        var preview = await PreviewAsync(database, owner, file);
        previewTimer.Stop();
        Assert.True(preview.Complete);
        Assert.Equal(25_000, preview.Totals.CopiesToAdd);

        database.ClearStatements();
        var applyTimer = Stopwatch.StartNew();
        var outcome = await ApplyAsync(database, owner, file, preview.Fingerprint);
        applyTimer.Stop();

        Assert.Equal(new CollectionImportApplyOutcome.Applied(new ManaBoxCsvImportApplied(25_000, 3, 0)), outcome);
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
        var preview = await PreviewAsync(database, owner, file);
        await ApplyAsync(database, owner, file, new string('0', 64));
        await ApplyAsync(database, owner, file, preview.Fingerprint);

        var events = database.Catalog.Logs.Entries.Where(static entry => entry.EventId.Id is >= 1730 and <= 1739).ToList();
        Assert.Equal([1730, 1732, 1731], events.Select(static entry => entry.EventId.Id));
        string[] sentinels = ["Lightning", "Counterspell", "LDG", "ldg", "ZZZ", "161", owner.ToString(), P1.ToString(), preview.SourceHash];
        Assert.All(events, entry => Assert.DoesNotContain(
            sentinels,
            sentinel => entry.SearchableText.Contains(sentinel, StringComparison.OrdinalIgnoreCase)));
        Assert.All(events, static entry => Assert.Contains("route=collection_import ", entry.Message, StringComparison.Ordinal));
        Assert.Contains("outcome=complete rowsRead=2 importableRows=1 skippedRows=1", events[0].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=stale reason=preview_fingerprint", events[1].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=committed", events[2].Message, StringComparison.Ordinal);
        Assert.Contains("skippedCodes=print_not_found:1", events[0].Message, StringComparison.Ordinal);
        Assert.Contains("copiesAdded=2", events[2].Message, StringComparison.Ordinal);
    }

    /// <summary>The pipeline and the registered ManaBox CSV provider, over the database's catalog and collection.</summary>
    private static (CollectionImportPipeline Pipeline, ManaBoxCsvImportProvider Provider) Imports(CollectionTestDatabase database) =>
    (
        new CollectionImportPipeline(
            database.Contexts,
            database.Catalog.Services.GetRequiredService<ICatalogImportResolver>(),
            database.Probe,
            new CollectionMutationNotifier(database.Observers, database.Logger<CollectionMutationNotifier>()),
            database.Faults,
            database.Catalog.Clock,
            database.Logger<CollectionImportPipeline>()),
        new ManaBoxCsvImportProvider(
            new CollectionImportPreviewBuilder(new CollectionImportResolver(database.Prints)),
            database.Logger<ManaBoxCsvImportProvider>()));

    private static async Task<CollectionImportPreview> PreviewAsync(CollectionTestDatabase database, Guid owner, byte[] file)
    {
        var (pipeline, provider) = Imports(database);
        var plan = await pipeline.PreviewAsync(provider, file, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, owner, Cancellation);
        return Assert.IsType<ManaBoxCsvImportPlan>(plan).Preview;
    }

    /// <summary>Applies <paramref name="file"/> again with <paramref name="previewFingerprint"/>, as the apply route does.</summary>
    private static Task<CollectionImportApplyOutcome> ApplyAsync(CollectionTestDatabase database, Guid owner, byte[] file, string previewFingerprint)
    {
        var (pipeline, provider) = Imports(database);
        return pipeline.ApplyAsync(provider, file, ManaBoxCsvImportProvider.AddMode, CollectionImportPlanInput.UseIds, previewFingerprint, owner, Transport, Cancellation);
    }

    /// <summary>Previews <paramref name="file"/>, then applies it with its own fingerprint.</summary>
    private static async Task<CollectionImportApplyOutcome> ApplyAsync(CollectionTestDatabase database, Guid owner, byte[] file) =>
        await ApplyAsync(database, owner, file, (await PreviewAsync(database, owner, file)).Fingerprint);

    /// <summary>The whole <c>cards</c> row of <paramref name="id"/> as PostgreSQL writes it as text, every column included.</summary>
    private static async Task<string> RowTextAsync(CollectionTestDatabase database, Guid id)
    {
        await using var connection = await database.Catalog.OpenAdminAsync(Cancellation);
        await using var command = new Npgsql.NpgsqlCommand("SELECT c::text FROM public.cards c WHERE c.id = @id", connection);
        command.Parameters.AddWithValue("id", id);
        return Assert.IsType<string>(await command.ExecuteScalarAsync(Cancellation));
    }

    private static string Line(string name, string setCode, string number, string foil, int quantity, string scryfallId = "", string condition = "near_mint") =>
        $"{name},{setCode},Ledger,{number},{foil},rare,{quantity},1,{scryfallId},1.00,false,false,false,{condition},en,false,USD,2026-11-30T18:00:00Z";

    private static byte[] File(params string[] lines) => Encoding.UTF8.GetBytes(string.Join('\n', [Header, .. lines]) + "\n");
}
