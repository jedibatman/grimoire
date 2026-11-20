using System.Data;
using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The catalog write lock (migrate-catalog-ingestion-operations design Decision 10): one
/// PostgreSQL transaction-scoped advisory lock, <c>pg_advisory_xact_lock(Key)</c>, that the
/// import finalize, the seed bootstrap, and pricing take before they write catalog rows, so
/// pricing can never resurrect a print an import just deleted. A second writer waits: a job
/// for as long as its attempt's cancellation token allows (the one-hour attempt timeout), and
/// <c>catalog-bootstrap</c> for at most <see cref="BootstrapMaxWait"/>.
/// </summary>
/// <remarks>
/// The lock belongs to the transaction that took it and is released only when that
/// transaction commits or rolls back (or its connection drops); there is no explicit unlock.
/// An import takes it as the first statement of its finalize transaction. Pricing, which
/// commits in chunks, holds it for its whole run through a <see cref="CatalogWriteLockLease"/>.
/// </remarks>
internal static class CatalogWriteLock
{
    /// <summary>The fixed 64-bit key: <c>GrmCatWr</c> in ASCII.</summary>
    public const long Key = 0x47726D4361745772;

    /// <summary>The longest <c>catalog-bootstrap</c> waits for the lock before it exits <c>1</c>.</summary>
    public static readonly TimeSpan BootstrapMaxWait = TimeSpan.FromMinutes(15);

    /// <summary>PostgreSQL's <c>lock_not_available</c>, raised when <c>lock_timeout</c> expires.</summary>
    internal const string LockNotAvailableSqlState = "55P03";

    /// <summary>
    /// Takes the lock on <paramref name="transaction"/>, waiting with no server-side bound
    /// (the command has no timeout) for as long as <paramref name="cancellationToken"/> allows.
    /// </summary>
    public static Task AcquireAsync(DbTransaction transaction, CancellationToken cancellationToken)
    {
        return AcquireCoreAsync(transaction, maxWait: null, cancellationToken);
    }

    /// <summary>
    /// Takes the lock on <paramref name="transaction"/>, waiting at most
    /// <paramref name="maxWait"/>. When the wait expires this throws
    /// <see cref="CatalogWriteLockTimeoutException"/>, and the transaction is aborted and must
    /// be rolled back. The transaction's own <c>lock_timeout</c> is restored once the lock is
    /// held, so later statements wait as they otherwise would.
    /// </summary>
    public static Task AcquireAsync(DbTransaction transaction, TimeSpan maxWait, CancellationToken cancellationToken)
    {
        if (maxWait <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxWait), maxWait, "The wait must be positive.");
        }

        return AcquireCoreAsync(transaction, maxWait, cancellationToken);
    }

    /// <summary>Whether the backend of <paramref name="connection"/> holds the lock now.</summary>
    public static async Task<bool> IsHeldAsync(DbConnection connection, DbTransaction? transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        // A bigint advisory key is stored as classid (high 32 bits), objid (low 32 bits),
        // and objsubid 1.
        command.CommandText = """
            SELECT EXISTS (
                SELECT 1
                FROM pg_catalog.pg_locks
                WHERE locktype = 'advisory'
                  AND pid = pg_catalog.pg_backend_pid()
                  AND granted
                  AND classid = ((@key >> 32) & 4294967295)::bigint::oid
                  AND objid = (@key & 4294967295)::bigint::oid
                  AND objsubid = 1)
            """;
        AddKey(command);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static async Task AcquireCoreAsync(DbTransaction transaction, TimeSpan? maxWait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        var connection = transaction.Connection
            ?? throw new InvalidOperationException("The transaction has already completed.");

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandTimeout = 0;
        AddKey(command);

        if (maxWait is not { } wait)
        {
            command.CommandText = "SELECT pg_catalog.pg_advisory_xact_lock(@key)";
            await command.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        command.CommandText = """
            SELECT pg_catalog.set_config('lock_timeout', @wait, true);
            SELECT pg_catalog.pg_advisory_xact_lock(@key);
            SELECT pg_catalog.set_config('lock_timeout', @previous, true);
            """;
        var waitParameter = command.CreateParameter();
        waitParameter.ParameterName = "wait";
        waitParameter.Value = Math.Max(1L, (long)Math.Ceiling(wait.TotalMilliseconds)).ToString(CultureInfo.InvariantCulture) + "ms";
        command.Parameters.Add(waitParameter);
        var previousParameter = command.CreateParameter();
        previousParameter.ParameterName = "previous";
        previousParameter.Value = await CurrentLockTimeoutAsync(connection, transaction, cancellationToken);
        command.Parameters.Add(previousParameter);

        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == LockNotAvailableSqlState)
        {
            throw new CatalogWriteLockTimeoutException(wait, exception);
        }
    }

    private static async Task<string> CurrentLockTimeoutAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT pg_catalog.current_setting('lock_timeout')";
        return (string)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private static void AddKey(DbCommand command)
    {
        var key = command.CreateParameter();
        key.ParameterName = "key";
        key.DbType = DbType.Int64;
        key.Value = Key;
        command.Parameters.Add(key);
    }
}

/// <summary>
/// The catalog write lock was not granted within the caller's bound; the transaction that
/// asked for it is aborted and must be rolled back.
/// </summary>
internal sealed class CatalogWriteLockTimeoutException : Exception
{
    public CatalogWriteLockTimeoutException()
        : base("The catalog write lock was not granted in time.")
    {
    }

    public CatalogWriteLockTimeoutException(string message)
        : base(message)
    {
    }

    public CatalogWriteLockTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public CatalogWriteLockTimeoutException(TimeSpan maxWait, Exception innerException)
        : base($"The catalog write lock was not granted within {maxWait}.", innerException)
    {
        MaxWait = maxWait;
    }

    public TimeSpan? MaxWait { get; }
}

/// <summary>
/// Holds the catalog write lock for a run that commits its writes in chunks on other
/// transactions (pricing, design Decision 9): its own <see cref="CatalogDbContext"/>,
/// connection, and transaction take the lock and do nothing else, and disposing the lease
/// rolls that transaction back, releasing the lock. If the holding connection drops, the
/// server releases the lock too, so the holder calls <see cref="EnsureHeldAsync"/> before
/// each chunk it writes.
/// </summary>
internal sealed class CatalogWriteLockLease : IAsyncDisposable
{
    private readonly CatalogDbContext _context;
    private readonly IDbContextTransaction _transaction;
    private int _disposed;

    private CatalogWriteLockLease(CatalogDbContext context, IDbContextTransaction transaction)
    {
        _context = context;
        _transaction = transaction;
    }

    /// <summary>Opens a holding transaction and waits for the lock as long as <paramref name="cancellationToken"/> allows.</summary>
    public static async Task<CatalogWriteLockLease> AcquireAsync(
        IDbContextFactory<CatalogDbContext> contexts,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contexts);

        var context = await contexts.CreateDbContextAsync(cancellationToken);
        IDbContextTransaction? transaction = null;
        try
        {
            transaction = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            await CatalogWriteLock.AcquireAsync(transaction.GetDbTransaction(), cancellationToken);
            return new CatalogWriteLockLease(context, transaction);
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            await context.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Throws <see cref="InvalidOperationException"/> unless the holding backend still holds
    /// the lock (a dropped connection or a terminated backend has released it).
    /// </summary>
    public async Task EnsureHeldAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        bool held;
        try
        {
            held = await CatalogWriteLock.IsHeldAsync(
                _context.Database.GetDbConnection(),
                _transaction.GetDbTransaction(),
                cancellationToken);
        }
        catch (DbException exception)
        {
            throw new InvalidOperationException("The catalog write lock lease lost its connection.", exception);
        }

        if (!held)
        {
            throw new InvalidOperationException("The catalog write lock lease no longer holds the lock.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _transaction.DisposeAsync();
        }
        finally
        {
            await _context.DisposeAsync();
        }
    }
}
