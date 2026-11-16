using System.Data;
using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// One connection holding one repeatable-read transaction that the server reports as
/// read-only, with every statement checked by <see cref="ReadOnlyStatementExecutor"/>.
/// The transaction is always rolled back; nothing is ever committed.
/// </summary>
internal sealed class ReadOnlyTransactionSession : IAsyncDisposable
{
    private readonly NpgsqlConnection _connection;
    private readonly NpgsqlTransaction _transaction;

    private ReadOnlyTransactionSession(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction)
    {
        _connection = connection;
        _transaction = transaction;
        Reader = new ReadOnlyStatementExecutor(connection, transaction);
    }

    public ReadOnlyStatementExecutor Reader { get; }

    /// <summary>
    /// Opens a connection from a hardened data source whose sessions default to
    /// read-only transactions, begins a repeatable-read transaction, and refuses to
    /// continue unless the server reports that transaction as read-only.
    /// </summary>
    public static async Task<ReadOnlyTransactionSession> BeginAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        NpgsqlTransaction? transaction = null;

        try
        {
            transaction = await connection.BeginTransactionAsync(
                IsolationLevel.RepeatableRead,
                cancellationToken);
            var session = new ReadOnlyTransactionSession(connection, transaction);
            var transactionReadOnly = await session.Reader.QuerySingleAsync(
                "SHOW transaction_read_only",
                static reader => reader.GetString(0),
                cancellationToken);

            if (!string.Equals(transactionReadOnly, "on", StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The inspection transaction is not read-only.");
            }

            return session;
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }

            await connection.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_connection.State == ConnectionState.Open)
            {
                await _transaction.RollbackAsync(CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is NpgsqlException or InvalidOperationException)
        {
            // A broken connection has already ended the transaction on the server.
        }
        finally
        {
            await _transaction.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }
}
