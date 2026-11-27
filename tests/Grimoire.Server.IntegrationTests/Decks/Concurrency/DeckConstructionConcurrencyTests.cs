using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Decks.Internal.Import.Preview;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Decks.Construction;
using Grimoire.Server.IntegrationTests.Decks.Import;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using NpgsqlTypes;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckServicesTestHost;
using Contracts = Grimoire.Server.Features.Decks.Contracts;

namespace Grimoire.Server.IntegrationTests.Decks.Concurrency;

/// <summary>
/// Deck construction serialization across connections: the fault seam holds one mutation at a
/// point while another connection runs, and <c>pg_stat_activity</c> shows when that one waits.
/// Each test asserts the final construction, the fingerprints, and that no partial apply was
/// ever visible to another connection.
/// </summary>
[Collection(DeckConcurrencyPostgreSqlTestGroup.Name)]
public sealed class DeckConstructionConcurrencyTests(PostgreSqlFixture fixture)
{
    private const string DeckLock = "FOR UPDATE";
    private const string CatalogLock = "FOR KEY SHARE";

    [Fact]
    public async Task AManualEntryAddThatCommitsFirstMakesTheWaitingApplyStale()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var add = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.Entry);

        var put = host.Construction.PutEntryAsync(owner, deckId, new DeckEntryPut("maybeboard", Plains, null, 2), Cancellation);
        await add.Reached;
        var mark = host.Mark();
        var apply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(DeckLock);
        Assert.False(apply.IsCompleted);
        add.Open();

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await put);
        Assert.IsType<DeckImportApplyOutcome.Stale>(await apply);
        var afterAdd = await host.ConstructionAsync(owner, deckId);
        Assert.Contains(afterAdd.Entries, static entry => entry.OracleCardId == Plains && entry.Quantity == 2);
        Assert.Equal(5, afterAdd.Entries.Count);
        Assert.NotEqual(preview.DeckFingerprint, afterAdd.ContentFingerprint);
        Assert.Equal("deck_fingerprint", host.Event(1852, mark)["reason"]);
        Assert.Equal(
            [(DeckConstructionFaultPoint.AfterDeckLock, 1)],
            host.Faults.VisitsOf(DeckMutationKind.ImportApply));
    }

    [Fact]
    public async Task AnApplyHoldingTheLockCommitsWholeBeforeAWaitingCommanderRemoval()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var before = await host.ConstructionAsync(owner, deckId);
        var atraxa = Assert.Single(before.Commanders);
        var preview = await host.PreviewAsync(
            owner,
            deckId,
            DeckImportMode.MergeAdd,
            "Commander\n1 Thrasios, Triton Hero\n\n3 Lightning Bolt\nSideboard\n1 Island");
        var apply = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply);

        var applying = host.ApplyAsync(owner, deckId, preview);
        await apply.Reached;
        var removal = host.Construction.RemoveCommanderAsync(owner, deckId, atraxa.Id, Cancellation);
        await host.WaitForLockWaitersAsync(DeckLock);
        Assert.Equal(Shape(before), Shape(await host.ConstructionAsync(owner, deckId)));
        Assert.False(removal.IsCompleted);
        apply.Open();

        var applied = Assert.IsType<DeckImportApplyOutcome.Applied>(await applying);
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await removal);
        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(
            DeckImportApplyTests.Expect(
                [("mainboard", LightningBolt, null, 4), ("mainboard", SolRing, null, 1), ("sideboard", Counterspell, null, 2),
                 ("sideboard", Island, null, 1), ("maybeboard", Forest, null, 1)],
                [(1, Thrasios, null)]),
            Shape(after));
        // The answer is the workspace read once the apply commits, so the waiting removal may
        // already show in it, with Atraxa gone; either way it holds the whole apply.
        Assert.Contains(applied.Workspace.Commanders, static commander => commander.OracleCardId == Thrasios);
        Assert.Contains(applied.Workspace.Entries, static entry => entry.OracleCardId == LightningBolt && entry.Quantity == 4);
        Assert.Contains(
            applied.Workspace.Entries,
            static entry => entry.Section == DeckSection.Sideboard && entry.OracleCardId == Island && entry.Quantity == 1);
        Assert.NotEqual(before.ContentFingerprint, applied.Workspace.DeckFingerprint);
    }

    [Fact]
    public async Task TheSamePreviewAppliedTwiceCommitsOnce()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "2 Island");
        var first = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply);
        var mark = host.Mark();

        var firstApply = host.ApplyAsync(owner, deckId, preview);
        await first.Reached;
        var secondApply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(DeckLock);
        first.Open();

        Assert.IsType<DeckImportApplyOutcome.Applied>(await firstApply);
        Assert.IsType<DeckImportApplyOutcome.Stale>(await secondApply);
        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(2, after.Entries.Single(static entry => entry.OracleCardId == Island).Quantity);
        Assert.Equal([1851, 1852], host.EventIds(mark).Order());
        Assert.Equal("deck_fingerprint", host.Event(1852, mark)["reason"]);
    }

    [Fact]
    public async Task ADeckDeletedWhileAnApplyWaitsIsNotFoundAndKeepsNoRows()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var deletion = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.Delete);

        var deleting = host.Construction.DeleteAsync(owner, deckId, Cancellation);
        await deletion.Reached;
        var mark = host.Mark();
        var apply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(DeckLock);
        deletion.Open();

        Assert.IsType<DeckConstructionOutcome.Deleted>(await deleting);
        Assert.IsType<DeckImportApplyOutcome.NotFound>(await apply);
        Assert.IsType<DeckImportApplyOutcome.NotFound>(await host.ApplyAsync(owner, deckId, preview));
        Assert.Equal([0L, 0L], await ChildRowCountsAsync(host, deckId));
        Assert.Equal([1822], host.EventIds(mark));
        Assert.DoesNotContain(host.Faults.VisitsOf(DeckMutationKind.ImportApply), static visit => visit.Point != DeckConstructionFaultPoint.AfterDeckLock);
    }

    [Fact]
    public async Task MutationsOfOtherDecksDoNotWaitForAHeldApply()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var sameOwnerDeck = await host.CreateDeckAsync(owner, "Second");
        var other = await host.NewUserAsync();
        var otherDeck = await host.CreateDeckAsync(other, "Theirs");
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var apply = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply);

        var applying = host.ApplyAsync(owner, deckId, preview);
        await apply.Reached;
        try
        {
            var own = host.Construction.PutEntryAsync(owner, sameOwnerDeck, new DeckEntryPut("mainboard", SolRing, null, 1), Cancellation);
            var theirs = host.Construction.PutEntryAsync(other, otherDeck, new DeckEntryPut("mainboard", SolRing, null, 1), Cancellation);
            var commander = host.Construction.DesignateCommanderAsync(other, otherDeck, new DeckCommanderDesignation(Krenko, null, null), Cancellation);
            var all = Task.WhenAll(own, theirs, commander);
            Assert.Same(all, await Task.WhenAny(all, Task.Delay(TimeSpan.FromSeconds(10), Cancellation)));
            Assert.All(await all, static outcome => Assert.IsType<DeckConstructionOutcome.Succeeded>(outcome));
            Assert.False(applying.IsCompleted);
        }
        finally
        {
            apply.Open();
        }

        Assert.IsType<DeckImportApplyOutcome.Applied>(await applying);
        Assert.Equal(DeckImportApplyTests.Expect([("mainboard", Island, null, 1)], []), Shape(await host.ConstructionAsync(owner, deckId)));
    }

    [Fact]
    public async Task ACommanderAddThatCommitsFirstMakesTheWaitingApplyStale()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "Commander\n1 Thrasios, Triton Hero");
        var designation = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.Commander);

        var designating = host.Construction.DesignateCommanderAsync(owner, deckId, new DeckCommanderDesignation(Tymna, TymnaC16, null), Cancellation);
        await designation.Reached;
        var apply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(DeckLock);
        designation.Open();

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await designating);
        Assert.IsType<DeckImportApplyOutcome.Stale>(await apply);
        Assert.Equal(
            [(0, Atraxa), (1, Tymna)],
            (await host.ConstructionAsync(owner, deckId)).Commanders.Select(static commander => (commander.Position, commander.OracleCardId)));
    }

    [Fact]
    public async Task AMetadataUpdateSerializesWithAnApplyWithoutMakingItStale()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var before = await host.ConstructionAsync(owner, deckId);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, "1 Island");
        var update = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.Update);
        host.Clock.Advance(TimeSpan.FromMinutes(1));

        var updating = host.Construction.UpdateMetadataAsync(owner, deckId, new DeckMetadataChange("Renamed", "modern", null), Cancellation);
        await update.Reached;
        var apply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(DeckLock);
        Assert.False(apply.IsCompleted);
        update.Open();

        Assert.IsType<DeckConstructionOutcome.Succeeded>(await updating);
        Assert.IsType<DeckImportApplyOutcome.Applied>(await apply);
        var after = await host.ConstructionAsync(owner, deckId);
        Assert.Equal(("Renamed", "modern"), (after.Name, after.Format));
        Assert.Equal(DeckImportApplyTests.Expect([("mainboard", Island, null, 1)], []), Shape(after));

        var reverse = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Forest");
        var applyFirst = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply);
        var applying = host.ApplyAsync(owner, deckId, reverse);
        await applyFirst.Reached;
        var renaming = host.Construction.UpdateMetadataAsync(owner, deckId, new DeckMetadataChange("Renamed Again", null, null), Cancellation);
        await host.WaitForLockWaitersAsync(DeckLock);
        Assert.Equal("Renamed", (await host.ConstructionAsync(owner, deckId)).Name);
        applyFirst.Open();

        Assert.IsType<DeckImportApplyOutcome.Applied>(await applying);
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await renaming);
        var final = await host.ConstructionAsync(owner, deckId);
        Assert.Equal("Renamed Again", final.Name);
        Assert.Equal(
            DeckImportApplyTests.Expect([("mainboard", Island, null, 1), ("mainboard", Forest, null, 1)], []),
            Shape(final));
        Assert.NotEqual(before.ContentFingerprint, final.ContentFingerprint);
    }

    [Fact]
    public async Task AListReadNeitherWaitsForNorSeesAnUncommittedCreateWithImport()
    {
        await using var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var create = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.CreateWithImport);

        var creating = host.Construction.CreateAsync(
            owner,
            new DeckCreateRequest("Imported", null, null, "Commander\n1 Krenko, Mob Boss\n\n4 Lightning Bolt"),
            Cancellation);
        await create.Reached;
        try
        {
            var list = host.Workspaces.ListAsync(owner, Cancellation);
            var commanderDecks = host.Reader.ListCommanderDecksAsync(owner, Cancellation);
            var reads = Task.WhenAll(list, commanderDecks);
            Assert.Same(reads, await Task.WhenAny(reads, Task.Delay(TimeSpan.FromSeconds(10), Cancellation)));
            Assert.Empty(await list);
            Assert.Empty(Assert.IsType<Contracts.DecksResult<IReadOnlyList<Contracts.DeckSummary>>.Available>(await commanderDecks).Value);
        }
        finally
        {
            create.Open();
        }

        var workspace = Assert.IsType<DeckConstructionOutcome.Created>(await creating).Workspace;
        Assert.Equal(workspace.Deck.Id, Assert.Single(await host.Workspaces.ListAsync(owner, Cancellation)).Id);
        Assert.Equal(
            DeckImportApplyTests.Expect([("mainboard", LightningBolt, null, 4)], [(0, Krenko, null)]),
            Shape(await host.ConstructionAsync(owner, workspace.Deck.Id)));
    }

    [Fact]
    public async Task AnApplyLocksTheDeckThenEveryReferencedCatalogRowWithoutTableLocks()
    {
        await using var host = await CreateAsync(fixture);
        var (owner, deckId) = await DeckImportApplyTests.SeedAsync(host);
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.MergeAdd, "1 Command Tower (CMD) 269\n1 Island");
        var locked = host.Faults.Hold(DeckConstructionFaultPoint.AfterCatalogLocks, DeckMutationKind.ImportApply);
        var written = host.Faults.Hold(DeckConstructionFaultPoint.BeforeCommit, DeckMutationKind.ImportApply);

        var applying = host.ApplyAsync(owner, deckId, preview);
        await locked.Reached;
        try
        {
            Assert.False(await host.CanLockForUpdateNowAsync("public.decks", deckId));
            foreach (var card in new[] { CommandTower, Island, LightningBolt, SolRing, Counterspell, Forest, Atraxa })
            {
                Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", card));
            }

            Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_prints", CommandTowerCmd));
            Assert.False(await host.CanLockForUpdateNowAsync("public.catalog_prints", AtraxaC16));
            Assert.True(await host.CanLockForUpdateNowAsync("public.catalog_oracle_cards", Krenko));
            Assert.Equal(["AccessShareLock"], await host.RelationLockModesAsync("public.deck_entries"));
            Assert.Equal(["AccessShareLock"], await host.RelationLockModesAsync("public.deck_commanders"));
        }
        finally
        {
            locked.Open();
        }

        await written.Reached;
        try
        {
            Assert.Equal(["AccessShareLock", "RowExclusiveLock"], await host.RelationLockModesAsync("public.deck_entries"));
            Assert.Equal(["AccessShareLock"], await host.RelationLockModesAsync("public.deck_commanders"));
        }
        finally
        {
            written.Open();
        }

        Assert.IsType<DeckImportApplyOutcome.Applied>(await applying);
        Assert.Equal(
            [(DeckConstructionFaultPoint.AfterDeckLock, 1), (DeckConstructionFaultPoint.AfterCatalogLocks, 1), (DeckConstructionFaultPoint.BeforeCommit, 1)],
            host.Faults.VisitsOf(DeckMutationKind.ImportApply));
    }

    public static TheoryData<string> ReplacementEndings => new() { "rolled back", "committed", "deadlocked again" };

    /// <summary>
    /// A replacement-shaped catalog transaction deletes Oracle card B, the apply locks A and
    /// waits on B, and the replacement then deletes A: PostgreSQL aborts the apply, which
    /// retries from the deck lock. The retry commits when the replacement rolls back, answers
    /// stale when it commits, and answers stale when the retry deadlocks again. The web role's
    /// <c>deadlock_timeout</c> is 3 seconds and the replacement's 30, so the apply, which waits
    /// first and checks first, is always the victim.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReplacementEndings))]
    public async Task AnApplyDeadlockedByACatalogReplacementRetriesOnce(string ending)
    {
        await using var host = await CreateAsync(fixture);
        await using var webDeadlockTimeout = await WebDeadlockTimeout.SetAsync(host, "3s");
        var owner = await host.NewUserAsync();
        var deckId = await host.CreateDeckAsync(owner);
        await host.PutEntryAsync(owner, deckId, "mainboard", Island, 1);
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.Order(Comparer<Guid>.Create(static (x, y) => string.CompareOrdinal(x.ToString(), y.ToString()))).ToArray();
        var (first, second) = (ids[0], ids[1]);
        var (firstName, secondName) = ($"Replacement Probe A {first:N}", $"Replacement Probe B {second:N}");
        await host.InsertSyntheticCardsAsync((first, firstName), (second, secondName));
        var preview = await host.PreviewAsync(owner, deckId, DeckImportMode.ReplaceAll, $"1 {firstName}\n1 {secondName}");
        Assert.True(preview.Complete);
        var before = await host.ConstructionAsync(owner, deckId);
        var retryReached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var retryGo = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Faults.Run(
            DeckConstructionFaultPoint.AfterDeckLock,
            DeckMutationKind.ImportApply,
            2,
            async token =>
            {
                retryReached.TrySetResult();
                await retryGo.Task.WaitAsync(TimeSpan.FromSeconds(60), token);
                if (ending == "deadlocked again")
                {
                    throw new PostgresException("deadlock detected", "ERROR", "ERROR", "40P01");
                }
            });

        await using var replacement = new NpgsqlConnection(fixture.AdminConnectionString);
        await replacement.OpenAsync(Cancellation);
        await using var transaction = await replacement.BeginTransactionAsync(Cancellation);
        await ExecuteAsync(replacement, transaction, "SET LOCAL deadlock_timeout = '30s'");
        await DeleteCardAsync(replacement, transaction, second);
        var mark = host.Mark();

        var apply = host.ApplyAsync(owner, deckId, preview);
        await host.WaitForLockWaitersAsync(CatalogLock);
        var deleteFirst = DeleteCardAsync(replacement, transaction, first);
        await retryReached.Task.WaitAsync(TimeSpan.FromSeconds(30), Cancellation);
        await deleteFirst;
        Assert.Equal(Shape(before), Shape(await host.ConstructionAsync(owner, deckId)));
        retryGo.TrySetResult();
        if (ending != "deadlocked again")
        {
            await host.WaitForLockWaitersAsync(CatalogLock);
            Assert.Equal(Shape(before), Shape(await host.ConstructionAsync(owner, deckId)));
        }

        if (ending == "committed")
        {
            await transaction.CommitAsync(Cancellation);
        }
        else
        {
            await transaction.RollbackAsync(Cancellation);
        }

        var outcome = await apply;
        var after = await host.ConstructionAsync(owner, deckId);
        var retried = host.Event(1825, mark);
        Assert.Equal("import_apply", retried["kind"]);
        switch (ending)
        {
            case "rolled back":
                Assert.IsType<DeckImportApplyOutcome.Applied>(outcome);
                Assert.Equal(
                    DeckImportApplyTests.Expect([("mainboard", first, null, 1), ("mainboard", second, null, 1)], []),
                    Shape(after));
                Assert.Equal([1851, 1825], host.EventIds(mark));
                Assert.Equal("committed", retried["outcome"]);
                break;
            case "committed":
                Assert.IsType<DeckImportApplyOutcome.Stale>(outcome);
                Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
                Assert.Equal([1852, 1825], host.EventIds(mark));
                Assert.Equal(("catalog_reference", "stale"), (host.Event(1852, mark)["reason"], retried["outcome"]));
                break;
            default:
                Assert.IsType<DeckImportApplyOutcome.Stale>(outcome);
                Assert.Equal(before.ContentFingerprint, after.ContentFingerprint);
                Assert.Equal([1852, 1825], host.EventIds(mark));
                Assert.Equal(("deadlock", "stale"), (host.Event(1852, mark)["reason"], retried["outcome"]));
                break;
        }

        Assert.DoesNotContain(host.Faults.VisitsOf(DeckMutationKind.ImportApply), static visit => visit.Attempt > 2);
        Assert.DoesNotContain(
            host.Faults.VisitsOf(DeckMutationKind.ImportApply),
            static visit => visit.Attempt == 1 && visit.Point != DeckConstructionFaultPoint.AfterDeckLock);
    }

    private static async Task<IReadOnlyList<long>> ChildRowCountsAsync(DeckServicesTestHost host, Guid deckId)
    {
        await using var connection = new NpgsqlConnection(host.Fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        var counts = new List<long>();
        foreach (var table in new[] { "public.deck_entries", "public.deck_commanders" })
        {
            await using var command = new NpgsqlCommand($"SELECT count(*) FROM {table} WHERE deck_id = @deck", connection);
            command.Parameters.AddWithValue("deck", NpgsqlDbType.Uuid, deckId);
            counts.Add((long)(await command.ExecuteScalarAsync(Cancellation))!);
        }

        return counts;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(Cancellation);
    }

    private static async Task DeleteCardAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid id)
    {
        await using var command = new NpgsqlCommand("DELETE FROM public.catalog_oracle_cards WHERE id = @id", connection, transaction);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
    }

    /// <summary>
    /// Sets the web role's <c>deadlock_timeout</c> in the test database and clears the app's
    /// pool so its next sessions use it; disposing resets the setting and clears the pool again.
    /// </summary>
    private sealed class WebDeadlockTimeout : IAsyncDisposable
    {
        private readonly DeckServicesTestHost _host;
        private readonly string _web;

        private WebDeadlockTimeout(DeckServicesTestHost host, string web)
        {
            _host = host;
            _web = web;
        }

        public static async Task<WebDeadlockTimeout> SetAsync(DeckServicesTestHost host, string timeout)
        {
            var web = host.Services.GetRequiredService<PlatformConnection>().ConnectionString;
            await AlterAsync(host, $"SET deadlock_timeout = ''{timeout}''");
            NpgsqlConnection.ClearPool(new NpgsqlConnection(web));
            await using var connection = new NpgsqlConnection(web);
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand("SHOW deadlock_timeout", connection);
            Assert.Equal(timeout, (string?)await command.ExecuteScalarAsync(Cancellation));
            return new WebDeadlockTimeout(host, web);
        }

        public async ValueTask DisposeAsync()
        {
            await AlterAsync(_host, "RESET deadlock_timeout");
            NpgsqlConnection.ClearPool(new NpgsqlConnection(_web));
        }

        private static async Task AlterAsync(DeckServicesTestHost host, string setting)
        {
            await using var connection = new NpgsqlConnection(host.Fixture.AdminConnectionString);
            await connection.OpenAsync(Cancellation);
            await using var command = new NpgsqlCommand(
                $"DO $$ BEGIN EXECUTE format('ALTER ROLE grimoire_web IN DATABASE %I {setting}', current_database()); END $$",
                connection);
            await command.ExecuteNonQueryAsync(Cancellation);
        }
    }
}
