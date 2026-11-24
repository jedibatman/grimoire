using System.Diagnostics;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.IntegrationTests.Persistence;
using Npgsql;
using NpgsqlTypes;
using static Grimoire.Server.IntegrationTests.Catalog.DeckSupport.DeckCatalogTestHost;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// The apply overload: <c>FOR KEY SHARE</c> on the given Oracle card and print rows, held on
/// the caller's transaction, Oracle cards before prints and each in ascending identifier
/// order, answering the identifiers no longer present. Order is observed by holding one row
/// in another session, letting the lock call wait on it, and probing which rows it already holds.
/// </summary>
[Collection(DeckCatalogPostgreSqlTestGroup.Name)]
public sealed class CatalogReferenceLockPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string OracleCards = "public.catalog_oracle_cards";
    private const string Prints = "public.catalog_prints";

    // As text, 7fff... sorts before 8000...; a signed comparison of the first field would not.
    private static readonly Guid LowOracleCard = Guid.Parse("7fffffff-ffff-4fff-bfff-fffffffffffe");
    private static readonly Guid HighOracleCard = Guid.Parse("80000000-0000-4000-8000-000000000002");
    private static readonly Guid LowPrint = Guid.Parse("7fffffff-ffff-4fff-bfff-ffffffffffff");
    private static readonly Guid HighPrint = Guid.Parse("80000000-0000-4000-8000-000000000001");
    private static readonly Guid OtherGameOracleCard = Guid.Parse("50000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherGamePrint = Guid.Parse("50000000-0000-0000-0000-000000000101");

    [Fact]
    public async Task PresentRowsAreLockedOnTheCallersTransactionUntilItEnds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateAsync(fixture);
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var locks = await host.Resolver.LockReferencesAsync([HighOracleCard, LowOracleCard], [LowPrint], transaction, cancellationToken);

        Assert.True(locks.AllPresent);
        Assert.Empty(locks.MissingOracleCardIds);
        Assert.Empty(locks.MissingPrintIds);
        Assert.False(await TryLockForUpdateNowAsync(OracleCards, LowOracleCard));
        Assert.False(await TryLockForUpdateNowAsync(OracleCards, HighOracleCard));
        Assert.False(await TryLockForUpdateNowAsync(Prints, LowPrint));
        Assert.True(await TryLockForUpdateNowAsync(Prints, HighPrint));
        Assert.True(await TryLockForKeyShareNowAsync(OracleCards, LowOracleCard));

        await transaction.RollbackAsync(cancellationToken);
        Assert.True(await TryLockForUpdateNowAsync(OracleCards, LowOracleCard));
        Assert.True(await TryLockForUpdateNowAsync(Prints, LowPrint));
    }

    [Fact]
    public async Task OracleCardsAreLockedInAscendingIdentifierOrder()
    {
        // Held: the higher row. The lower one is already locked while the call waits.
        var probe = await ProbeWhileWaitingAsync(
            held: (OracleCards, HighOracleCard),
            oracleCardIds: [HighOracleCard, LowOracleCard],
            printIds: [],
            probed: (OracleCards, LowOracleCard));
        Assert.False(probe);

        // Held: the lower row. The higher one is not locked yet while the call waits.
        probe = await ProbeWhileWaitingAsync(
            held: (OracleCards, LowOracleCard),
            oracleCardIds: [HighOracleCard, LowOracleCard],
            printIds: [],
            probed: (OracleCards, HighOracleCard));
        Assert.True(probe);
    }

    [Fact]
    public async Task PrintsAreLockedInAscendingIdentifierOrderAfterTheOracleCards()
    {
        Assert.False(await ProbeWhileWaitingAsync(
            held: (Prints, HighPrint),
            oracleCardIds: [LowOracleCard],
            printIds: [HighPrint, LowPrint],
            probed: (Prints, LowPrint)));
        Assert.True(await ProbeWhileWaitingAsync(
            held: (Prints, LowPrint),
            oracleCardIds: [LowOracleCard],
            printIds: [HighPrint, LowPrint],
            probed: (Prints, HighPrint)));

        // Waiting on an Oracle card: no print is locked yet, though its identifier is lower.
        Assert.True(await ProbeWhileWaitingAsync(
            held: (OracleCards, HighOracleCard),
            oracleCardIds: [HighOracleCard],
            printIds: [LowPrint],
            probed: (Prints, LowPrint)));

        // Waiting on a print: every Oracle card is already locked.
        Assert.False(await ProbeWhileWaitingAsync(
            held: (Prints, LowPrint),
            oracleCardIds: [HighOracleCard],
            printIds: [LowPrint],
            probed: (OracleCards, HighOracleCard)));
    }

    [Fact]
    public async Task IdentifiersNoLongerPresentAreAnswered()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateAsync(fixture);
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var missingOracleCard = Guid.Parse("d0000000-0000-4000-8000-0000000000fe");
        var missingPrint = Guid.Parse("d0000000-0000-4000-8000-00000000fffe");

        var locks = await host.Resolver.LockReferencesAsync(
            [LowOracleCard, missingOracleCard, OtherGameOracleCard, LowOracleCard],
            [missingPrint, LowPrint, OtherGamePrint],
            transaction,
            cancellationToken);

        Assert.False(locks.AllPresent);
        Assert.Equal(new HashSet<Guid> { missingOracleCard, OtherGameOracleCard }, locks.MissingOracleCardIds.ToHashSet());
        Assert.Equal(new HashSet<Guid> { missingPrint, OtherGamePrint }, locks.MissingPrintIds.ToHashSet());
        Assert.False(await TryLockForUpdateNowAsync(OracleCards, LowOracleCard));
        Assert.True(await TryLockForUpdateNowAsync(OracleCards, OtherGameOracleCard));
        await transaction.RollbackAsync(cancellationToken);
    }

    [Fact]
    public async Task NothingToLockRunsNoQuery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateAsync(fixture);
        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        DeckCatalogReferenceLocks locks;
        using (var counter = new NpgsqlCommandCounter())
        {
            locks = await host.Resolver.LockReferencesAsync([], [], transaction, cancellationToken);
            Assert.Equal(0, counter.Count);
        }

        Assert.True(locks.AllPresent);
        await transaction.RollbackAsync(cancellationToken);
    }

    /// <summary>
    /// Holds one row <c>FOR UPDATE</c> in another session, starts the lock call, waits until
    /// it blocks on that row, and answers whether the probed row could then be locked
    /// <c>FOR UPDATE NOWAIT</c>, that is whether the call had not locked it yet.
    /// </summary>
    private async Task<bool> ProbeWhileWaitingAsync(
        (string Table, Guid Id) held,
        IReadOnlyCollection<Guid> oracleCardIds,
        IReadOnlyCollection<Guid> printIds,
        (string Table, Guid Id) probed)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await CreateAsync(fixture);

        await using var holder = new NpgsqlConnection(fixture.MigratorConnectionString);
        await holder.OpenAsync(cancellationToken);
        await using var holderTransaction = await holder.BeginTransactionAsync(cancellationToken);
        Assert.True(await LockNowAsync(holder, holderTransaction, held.Table, held.Id, "FOR UPDATE NOWAIT"));

        await using var connection = await host.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var locking = host.Resolver.LockReferencesAsync(oracleCardIds, printIds, transaction, timeout.Token);

        await WaitUntilBlockedAsync(connection.ProcessID, cancellationToken);
        Assert.False(locking.IsCompleted);
        var free = await TryLockForUpdateNowAsync(probed.Table, probed.Id);

        await holderTransaction.RollbackAsync(cancellationToken);
        Assert.True((await locking).AllPresent);
        await transaction.RollbackAsync(cancellationToken);
        return free;
    }

    private async Task WaitUntilBlockedAsync(int processId, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(20))
        {
            await using var command = new NpgsqlCommand(
                "SELECT wait_event_type FROM pg_catalog.pg_stat_activity WHERE pid = @pid",
                connection);
            command.Parameters.AddWithValue("pid", NpgsqlDbType.Integer, processId);
            if (await command.ExecuteScalarAsync(cancellationToken) is "Lock")
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), cancellationToken);
        }

        Assert.Fail("The lock call never waited on the held row.");
    }

    private Task<bool> TryLockForUpdateNowAsync(string table, Guid id)
    {
        return TryLockNowAsync(table, id, "FOR UPDATE NOWAIT");
    }

    private Task<bool> TryLockForKeyShareNowAsync(string table, Guid id)
    {
        return TryLockNowAsync(table, id, "FOR KEY SHARE NOWAIT");
    }

    private async Task<bool> TryLockNowAsync(string table, Guid id, string lockClause)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var locked = await LockNowAsync(connection, transaction, table, id, lockClause);
        await transaction.RollbackAsync(cancellationToken);
        return locked;
    }

    private static async Task<bool> LockNowAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string table,
        Guid id,
        string lockClause)
    {
        await using var command = new NpgsqlCommand($"SELECT id FROM {table} WHERE id = @id {lockClause}", connection, transaction);
        command.Parameters.AddWithValue("id", NpgsqlDbType.Uuid, id);
        try
        {
            Assert.Equal(id, await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
            return true;
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.LockNotAvailable)
        {
            return false;
        }
    }
}
