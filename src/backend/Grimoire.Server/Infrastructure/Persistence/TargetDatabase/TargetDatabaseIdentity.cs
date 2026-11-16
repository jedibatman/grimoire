using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>
/// Identifies one database on one PostgreSQL cluster: the server's
/// <c>system_identifier</c> from <c>pg_control_system()</c> and
/// <c>current_database()</c>. Host names are never part of it, because several
/// aliases can reach the same server, and there is no OID fallback, because separate
/// clusters usually assign the same first database OID.
/// </summary>
public sealed record TargetDatabaseIdentity(string SystemIdentifier, string Database)
{
    internal const string ReadSql =
        "SELECT system_identifier::text, current_database()::text FROM pg_catalog.pg_control_system()";

    /// <summary>The <c>&lt;server-identity&gt;:&lt;database&gt;</c> form the preflight prints.</summary>
    public string Value => $"{SystemIdentifier}:{Database}";

    public override string ToString() => Value;

    /// <summary>
    /// Parses <c>&lt;server-identity&gt;:&lt;database&gt;</c>. The server identity is the
    /// decimal system identifier; the database name is everything after the first colon.
    /// </summary>
    public static bool TryParse(string? value, out TargetDatabaseIdentity identity)
    {
        identity = null!;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var separator = value.IndexOf(':', StringComparison.Ordinal);
        if (separator <= 0 || separator == value.Length - 1)
        {
            return false;
        }

        var systemIdentifier = value[..separator];
        var database = value[(separator + 1)..];
        if (systemIdentifier.Length > 20 || !systemIdentifier.All(char.IsAsciiDigit) ||
            database.Length > 63 || database.Any(char.IsControl))
        {
            return false;
        }

        identity = new TargetDatabaseIdentity(systemIdentifier, database);
        return true;
    }

    /// <summary>
    /// Reads the identity through <paramref name="connection"/>. Returns <c>null</c>
    /// when the connected role cannot execute <c>pg_control_system()</c>; every other
    /// failure propagates.
    /// </summary>
    public static async Task<TargetDatabaseIdentity?> TryReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        try
        {
            await using var command = new NpgsqlCommand(ReadSql, connection, transaction);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            return new TargetDatabaseIdentity(reader.GetString(0), reader.GetString(1));
        }
        catch (PostgresException exception)
            when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return null;
        }
    }

    internal static async Task<TargetDatabaseIdentity?> TryReadAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);

        try
        {
            return await reader.QuerySingleAsync(
                ReadSql,
                static row => new TargetDatabaseIdentity(row.GetString(0), row.GetString(1)),
                cancellationToken);
        }
        catch (PostgresException exception)
            when (exception.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return null;
        }
    }
}
