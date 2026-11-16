using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>The marker row's origin.</summary>
public enum TargetMarkerOrigin
{
    /// <summary>The target's own create path made the adopted tables.</summary>
    Created,

    /// <summary>An explicit <c>--adopt-existing-identity</c> run verified existing tables.</summary>
    Adopted
}

/// <summary>
/// The singleton <c>grimoire_platform.target_database_marker</c> row as the guard reads
/// it: which database it was stamped on and which adopted-shape manifest it matched.
/// </summary>
public sealed record TargetDatabaseMarkerState(
    TargetMarkerOrigin Origin,
    TargetDatabaseIdentity Identity,
    string ManifestVersion);

/// <summary>
/// The marker's entity mapping on <see cref="PlatformDbContext"/>. Only migrations use
/// it; the guard and the stamp step read and write the row with raw SQL on the
/// migration lock connection.
/// </summary>
public sealed class TargetDatabaseMarker
{
    public const int SingletonId = 1;
    public const string TableName = "target_database_marker";
    public const string CreatedOrigin = "created";
    public const string AdoptedOrigin = "adopted";

    public int Id { get; private set; } = SingletonId;

    public Guid MarkerId { get; private set; }

    public string Origin { get; private set; } = string.Empty;

    public string DatabaseName { get; private set; } = string.Empty;

    public string ServerIdentity { get; private set; } = string.Empty;

    public string ManifestVersion { get; private set; } = string.Empty;

    public DateTimeOffset StampedAtUtc { get; private set; }

    public string? PreviousServerIdentity { get; private set; }

    public string? PreviousDatabaseName { get; private set; }
}

internal static class TargetDatabaseMarkerStore
{
    private const string QualifiedTable =
        $"{PlatformDbContext.SchemaName}.{TargetDatabaseMarker.TableName}";

    private const string TableExistsSql = $"""
        SELECT EXISTS (
            SELECT 1
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace
              ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = '{PlatformDbContext.SchemaName}'
              AND relation.relname = '{TargetDatabaseMarker.TableName}')
        """;

    private const string ReadSql = $"""
        SELECT origin, server_identity, database_name, manifest_version
        FROM {QualifiedTable}
        WHERE id = 1
        """;

    private const string InsertSql = $"""
        INSERT INTO {QualifiedTable}
            (id, marker_id, origin, database_name, server_identity, manifest_version, stamped_at_utc)
        VALUES
            (1, @markerId, @origin, @database, @serverIdentity,
             @manifestVersion, now())
        """;

    private const string RestampSql = $"""
        UPDATE {QualifiedTable}
        SET previous_server_identity = server_identity,
            previous_database_name = database_name,
            server_identity = @serverIdentity,
            database_name = @database,
            manifest_version = @manifestVersion,
            stamped_at_utc = now()
        WHERE id = 1
        """;

    /// <summary>
    /// Reads the marker, or <c>null</c> when the marker table or row does not exist.
    /// Reading a marker table the role cannot select from throws <c>42501</c>.
    /// </summary>
    public static async Task<TargetDatabaseMarkerState?> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        await using (var exists = new NpgsqlCommand(TableExistsSql, connection, transaction))
        {
            if (!(bool)(await exists.ExecuteScalarAsync(cancellationToken))!)
            {
                return null;
            }
        }

        await using var command = new NpgsqlCommand(ReadSql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var origin = reader.GetString(0) switch
        {
            TargetDatabaseMarker.CreatedOrigin => TargetMarkerOrigin.Created,
            TargetDatabaseMarker.AdoptedOrigin => TargetMarkerOrigin.Adopted,
            _ => throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.MarkerMismatch,
                "marker")
        };

        return new TargetDatabaseMarkerState(
            origin,
            new TargetDatabaseIdentity(reader.GetString(1), reader.GetString(2)),
            reader.GetString(3));
    }

    public static async Task InsertAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TargetMarkerOrigin origin,
        TargetDatabaseIdentity identity,
        string manifestVersion,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(InsertSql, connection, transaction);
        command.Parameters.AddWithValue("markerId", NpgsqlDbType.Uuid, Guid.NewGuid());
        command.Parameters.AddWithValue(
            "origin",
            NpgsqlDbType.Varchar,
            origin == TargetMarkerOrigin.Created
                ? TargetDatabaseMarker.CreatedOrigin
                : TargetDatabaseMarker.AdoptedOrigin);
        AddIdentity(command, identity, manifestVersion);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Records the current identity on the existing marker, keeping its origin and
    /// moving the identity it held into the previous-identity columns.
    /// </summary>
    public static async Task RestampAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        TargetDatabaseIdentity identity,
        string manifestVersion,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(RestampSql, connection, transaction);
        AddIdentity(command, identity, manifestVersion);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new TargetDatabaseRefusedException(
                TargetDatabaseRefusalReasons.RestampMarkerMissing,
                "marker");
        }
    }

    private static void AddIdentity(
        NpgsqlCommand command,
        TargetDatabaseIdentity identity,
        string manifestVersion)
    {
        command.Parameters.AddWithValue("database", NpgsqlDbType.Text, identity.Database);
        command.Parameters.AddWithValue(
            "serverIdentity",
            NpgsqlDbType.Text,
            identity.SystemIdentifier);
        command.Parameters.AddWithValue("manifestVersion", NpgsqlDbType.Varchar, manifestVersion);
    }
}
