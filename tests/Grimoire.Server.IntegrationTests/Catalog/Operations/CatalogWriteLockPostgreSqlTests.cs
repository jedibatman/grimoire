using System.Data;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.Operations;

/// <summary>
/// The Slice 4 catalog operations PostgreSQL collection: one fixture container shared by
/// the write lock tests and, as they land, the ingestion and recurring-work database tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CatalogOperationsPostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "catalog-operations-postgresql";
}

/// <summary>
/// The catalog write lock contract (design Decision 10, task 4.1): one transaction-scoped
/// advisory lock on a fixed key, a bounded wait for <c>catalog-bootstrap</c>, and a lease that
/// holds it across chunked commits for pricing.
/// </summary>
[Collection(CatalogOperationsPostgreSqlTestGroup.Name)]
public sealed class CatalogWriteLockPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void KeyIsTheFixedConstantAndDiffersFromTheMigrateLock()
    {
        Assert.Equal(0x47726D4361745772, CatalogWriteLock.Key);
        Assert.NotEqual(PlatformMigrationRunner.MigrationLockKey, CatalogWriteLock.Key);
        Assert.Equal(TimeSpan.FromMinutes(15), CatalogWriteLock.BootstrapMaxWait);
    }

    [Fact]
    public async Task LockIsHeldUntilItsTransactionEndsAndExcludesASecondWriter()
    {
        await using var first = await OpenWebAsync();
        await using var second = await OpenWebAsync();
        await using var firstTransaction = await first.BeginTransactionAsync(Cancellation);

        await CatalogWriteLock.AcquireAsync(firstTransaction, Cancellation);

        Assert.True(await CatalogWriteLock.IsHeldAsync(first, firstTransaction, Cancellation));
        Assert.Equal(1L, await CountHoldersAsync());

        await using (var refused = await second.BeginTransactionAsync(Cancellation))
        {
            var exception = await Assert.ThrowsAsync<CatalogWriteLockTimeoutException>(() =>
                CatalogWriteLock.AcquireAsync(refused, TimeSpan.FromMilliseconds(200), Cancellation));
            Assert.Equal(TimeSpan.FromMilliseconds(200), exception.MaxWait);
            await refused.RollbackAsync(Cancellation);
        }

        await firstTransaction.CommitAsync(Cancellation);
        Assert.Equal(0L, await CountHoldersAsync());

        await using var granted = await second.BeginTransactionAsync(Cancellation);
        await CatalogWriteLock.AcquireAsync(granted, TimeSpan.FromSeconds(5), Cancellation);
        Assert.True(await CatalogWriteLock.IsHeldAsync(second, granted, Cancellation));
        await granted.RollbackAsync(Cancellation);
        Assert.Equal(0L, await CountHoldersAsync());
    }

    [Fact]
    public async Task BoundedWaitRestoresTheTransactionsLockTimeout()
    {
        await using var connection = await OpenWebAsync();
        await using var transaction = await connection.BeginTransactionAsync(Cancellation);
        await using (var set = new NpgsqlCommand("SET LOCAL lock_timeout = '7s'", connection, transaction))
        {
            await set.ExecuteNonQueryAsync(Cancellation);
        }

        await CatalogWriteLock.AcquireAsync(transaction, TimeSpan.FromSeconds(5), Cancellation);

        await using var read = new NpgsqlCommand("SELECT current_setting('lock_timeout')", connection, transaction);
        Assert.Equal("7s", (string)(await read.ExecuteScalarAsync(Cancellation))!);
        await transaction.RollbackAsync(Cancellation);
    }

    [Fact]
    public async Task UnboundedWaitBlocksUntilTheHolderCommitsAndHonoursCancellation()
    {
        await using var holder = await OpenWebAsync();
        await using var waiter = await OpenWebAsync();
        await using var holding = await holder.BeginTransactionAsync(Cancellation);
        await CatalogWriteLock.AcquireAsync(holding, Cancellation);

        await using (var cancelled = await waiter.BeginTransactionAsync(Cancellation))
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(300));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                CatalogWriteLock.AcquireAsync(cancelled, timeout.Token));
            await cancelled.RollbackAsync(Cancellation);
        }

        await using var waiting = await waiter.BeginTransactionAsync(Cancellation);
        var acquire = CatalogWriteLock.AcquireAsync(waiting, Cancellation);
        await Task.Delay(TimeSpan.FromMilliseconds(200), Cancellation);
        Assert.False(acquire.IsCompleted);

        await holding.CommitAsync(Cancellation);
        await acquire.WaitAsync(TimeSpan.FromSeconds(10), Cancellation);
        Assert.True(await CatalogWriteLock.IsHeldAsync(waiter, waiting, Cancellation));
        await waiting.RollbackAsync(Cancellation);
    }

    [Fact]
    public async Task LeaseHoldsTheLockAcrossChunkCommitsAndReleasesOnDispose()
    {
        var contexts = new WebCatalogContexts(fixture.TargetWebConnectionString);
        await using var writer = await OpenWebAsync();

        var lease = await CatalogWriteLockLease.AcquireAsync(contexts, Cancellation);
        try
        {
            for (var chunk = 0; chunk < 2; chunk++)
            {
                await lease.EnsureHeldAsync(Cancellation);
                await using var transaction = await writer.BeginTransactionAsync(IsolationLevel.ReadCommitted, Cancellation);
                await using (var select = new NpgsqlCommand("SELECT 1", writer, transaction))
                {
                    await select.ExecuteScalarAsync(Cancellation);
                }

                await transaction.CommitAsync(Cancellation);
                Assert.Equal(1L, await CountHoldersAsync());
            }

            await using var other = await writer.BeginTransactionAsync(Cancellation);
            await Assert.ThrowsAsync<CatalogWriteLockTimeoutException>(() =>
                CatalogWriteLock.AcquireAsync(other, TimeSpan.FromMilliseconds(200), Cancellation));
            await other.RollbackAsync(Cancellation);
        }
        finally
        {
            await lease.DisposeAsync();
        }

        Assert.Equal(0L, await CountHoldersAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => lease.EnsureHeldAsync(Cancellation));
    }

    [Fact]
    public async Task LeaseReportsALostHoldingConnection()
    {
        var contexts = new WebCatalogContexts(fixture.TargetWebConnectionString);
        await using var lease = await CatalogWriteLockLease.AcquireAsync(contexts, Cancellation);
        await lease.EnsureHeldAsync(Cancellation);

        await fixture.ExecuteTargetAdminAsync(
            $"""
            SELECT pg_terminate_backend(pid)
            FROM pg_locks
            WHERE locktype = 'advisory'
              AND classid = {CatalogWriteLock.Key >> 32}
              AND objid = {CatalogWriteLock.Key & 0xFFFFFFFF}
              AND objsubid = 1
            """,
            Cancellation);

        await Assert.ThrowsAsync<InvalidOperationException>(() => lease.EnsureHeldAsync(Cancellation));
        Assert.Equal(0L, await CountHoldersAsync());
    }

    private async Task<NpgsqlConnection> OpenWebAsync()
    {
        var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(Cancellation);
        return connection;
    }

    private async Task<long> CountHoldersAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            SELECT count(*)
            FROM pg_locks
            WHERE locktype = 'advisory' AND granted
              AND classid = ((@key >> 32) & 4294967295)::bigint::oid
              AND objid = (@key & 4294967295)::bigint::oid
              AND objsubid = 1
            """,
            connection);
        command.Parameters.AddWithValue("key", CatalogWriteLock.Key);
        return (long)(await command.ExecuteScalarAsync(Cancellation))!;
    }

    private sealed class WebCatalogContexts(string connectionString) : IDbContextFactory<CatalogDbContext>
    {
        public CatalogDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<CatalogDbContext>();
            CatalogDbContextOptions.Configure(options, connectionString);
            return new CatalogDbContext(options.Options);
        }
    }
}
