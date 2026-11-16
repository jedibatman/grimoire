using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// Runs raw SQL on an open connection, checking every statement against
/// <see cref="ReadOnlyCommandPolicy"/> before it is sent. A statement the policy
/// does not classify as a read throws <see cref="ReadOnlyCommandRejectedException"/>
/// and never reaches the server. It is the raw-SQL counterpart of
/// <see cref="ReadOnlyCommandInterceptor"/>.
/// </summary>
internal sealed class ReadOnlyStatementExecutor(
    NpgsqlConnection connection,
    NpgsqlTransaction? transaction)
{
    public async Task<IReadOnlyList<T>> QueryAsync<T>(
        string commandText,
        Action<NpgsqlParameterCollection>? bindParameters,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(map);

        await using var command = CreateCommand(commandText);
        bindParameters?.Invoke(command.Parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();

        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }

    public async Task<T> QuerySingleAsync<T>(
        string commandText,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken)
    {
        var rows = await QueryAsync(commandText, null, map, cancellationToken);
        return rows.Count == 1
            ? rows[0]
            : throw new InvalidOperationException("A single-row read returned another row count.");
    }

    private NpgsqlCommand CreateCommand(string commandText)
    {
        if (!ReadOnlyCommandPolicy.IsRead(commandText))
        {
            throw new ReadOnlyCommandRejectedException();
        }

        return new NpgsqlCommand(commandText, connection, transaction);
    }
}
