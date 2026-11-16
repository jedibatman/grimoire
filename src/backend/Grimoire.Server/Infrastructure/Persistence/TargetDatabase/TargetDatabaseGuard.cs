using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Infrastructure.Persistence.TargetDatabase;

/// <summary>How strictly the guard treats a database without a marker.</summary>
public enum TargetGuardPolicy
{
    /// <summary><c>web</c>: an empty unmarked database is pending, not refused.</summary>
    Web,

    /// <summary><c>migrate</c>: an empty unmarked database is created; opt-ins apply.</summary>
    Migrate,

    /// <summary>A writing one-shot mode: a missing marker is refused.</summary>
    MarkedWriter
}

/// <summary>
/// The one list of runtime modes and the guard policy each runs. Every mode that opens
/// a target-database connection (<c>ConnectionStrings:Platform</c>, or
/// <c>ConnectionStrings:PlatformMigrations</c> for <c>migrate</c>) runs the guard before
/// any DDL or DML; a mode that opens neither is exempt and maps to <c>null</c>. Web and
/// <c>migrate</c> pass their policy to the guard directly; <see cref="TargetOneShotGuard"/>
/// looks a one-shot mode up here and throws for a mode missing from the list, and
/// <c>EveryDeclaredModeIsInThePolicyTable</c> fails the build's tests for one.
/// </summary>
public static class TargetDatabaseGuardModes
{
    public static TargetGuardPolicy? PolicyFor(TargetRuntimeMode mode)
    {
        return mode switch
        {
            TargetRuntimeMode.Web => TargetGuardPolicy.Web,
            TargetRuntimeMode.Migrate => TargetGuardPolicy.Migrate,
            TargetRuntimeMode.InspectLegacy => TargetGuardPolicy.MarkedWriter,
            TargetRuntimeMode.PromoteAdmin => TargetGuardPolicy.MarkedWriter,

            // Opens only its own read-only inspection connection, never the platform one.
            TargetRuntimeMode.InspectLegacyIdentity => null,
            _ => throw new InvalidOperationException("The runtime mode has no target-database guard policy.")
        };
    }
}

/// <summary>What the guard found on a database it accepted.</summary>
public sealed record TargetGuardOutcome(
    TargetDatabaseIdentity Identity,
    TargetDatabaseMarkerState? Marker,
    TargetMigrationIntent Intent,
    string? PendingReason)
{
    public bool IsPending => PendingReason is not null;
}

/// <summary>
/// The target-database guard (design Decision 4). It reads only <c>pg_catalog</c>,
/// server functions, <c>pg_stat_activity</c>, connection configuration, and the marker
/// row, so a refused run writes nothing. Refusals throw
/// <see cref="TargetDatabaseRefusedException"/> with a fixed reason and object class.
/// </summary>
public sealed class TargetDatabaseGuard(
    IEnumerable<TargetAdoptedTable> adoptedTables,
    IConfiguration configuration,
    ILegacyCatalogConnectionProvider legacyCatalog,
    ILogger<TargetDatabaseGuard> logger) : IAsyncDisposable
{
    /// <summary>The marker is missing on a database with no adopted or Phoenix table.</summary>
    public const string MarkerMissingPendingReason = "target_marker_missing";

    private const string PhoenixMarkersSql = """
        SELECT EXISTS (
            SELECT 1
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace
              ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'public'
              AND (relation.relname IN ('schema_migrations', 'users_tokens')
                   OR left(relation.relname, 6) = 'oauth_')
              AND relation.relkind IN ('r', 'p', 'v', 'm', 'f'))
        """;

    private const string AdoptedTablesSql = """
        SELECT EXISTS (
            SELECT 1
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace
              ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname || '.' || relation.relname = ANY (@tables))
        """;

    /// <summary>
    /// Other sessions on this database. Without <c>pg_read_all_stats</c> PostgreSQL
    /// hides another role's <c>backend_type</c> as NULL, so NULL counts as a client and
    /// the check fails closed.
    /// </summary>
    private const string OtherSessionsSql = """
        SELECT count(*)
        FROM pg_catalog.pg_stat_activity
        WHERE datname = current_database()
          AND pid <> pg_backend_pid()
          AND (backend_type IS NULL OR backend_type = 'client backend')
        """;

    private readonly string[] _adoptedTables = [.. adoptedTables
        .Select(static table => table.QualifiedName)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)];

    private readonly Lazy<LegacyIdentityInspectionConnectionProvider> _inspection = new(() =>
        LegacyIdentityInspectionConnectionProvider.Create(
            PersistenceConfiguration.GetLegacyIdentityInspectionConnectionString(configuration)));

    private readonly HashSet<string> _fallbackWarned = new(StringComparer.Ordinal);

    public IReadOnlyList<string> AdoptedTables => _adoptedTables;

    /// <summary>
    /// Runs every guard rule against <paramref name="connection"/>, which reaches the
    /// platform database as <paramref name="platformConnectionString"/> describes.
    /// </summary>
    public async Task<TargetGuardOutcome> EvaluateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string platformConnectionString,
        TargetGuardPolicy policy,
        TargetMigrationArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(arguments);

        if (policy != TargetGuardPolicy.Migrate && arguments.OptInIdentity is not null)
        {
            throw new InvalidOperationException("Only migrate takes an adoption or re-stamp opt-in.");
        }

        var identity = await TargetDatabaseIdentity.TryReadAsync(connection, transaction, cancellationToken)
            ?? throw Refused(TargetDatabaseRefusalReasons.IdentityUnreadable, "server_identity");

        await RefuseLegacyDatabaseAsync(identity, platformConnectionString, cancellationToken);

        var phoenixMarkers = await ScalarAsync<bool>(
            connection,
            transaction,
            PhoenixMarkersSql,
            null,
            cancellationToken);
        var adoptedTablesPresent = _adoptedTables.Length > 0 && await ScalarAsync<bool>(
            connection,
            transaction,
            AdoptedTablesSql,
            command => command.Parameters.AddWithValue(
                "tables",
                NpgsqlDbType.Array | NpgsqlDbType.Text,
                _adoptedTables),
            cancellationToken);
        var marker = await TargetDatabaseMarkerStore.ReadAsync(connection, transaction, cancellationToken);

        if (arguments.AdoptExistingIdentity is { } adopt)
        {
            if (marker is not null)
            {
                throw Refused(TargetDatabaseRefusalReasons.OptInMarkerPresent, "marker");
            }

            RequireOptInMatches(adopt, identity);
            if (!adoptedTablesPresent)
            {
                throw Refused(TargetDatabaseRefusalReasons.OptInNothingToAdopt, "adopted_table");
            }

            return new TargetGuardOutcome(identity, null, TargetMigrationIntent.Adopt, null);
        }

        if (arguments.RestampTargetMarker is { } restamp)
        {
            if (marker is null)
            {
                throw Refused(TargetDatabaseRefusalReasons.RestampMarkerMissing, "marker");
            }

            RequireOptInMatches(restamp, identity);
            if (phoenixMarkers && marker.Origin != TargetMarkerOrigin.Adopted)
            {
                throw Refused(TargetDatabaseRefusalReasons.PhoenixMarkers, "phoenix_table");
            }

            return new TargetGuardOutcome(identity, marker, TargetMigrationIntent.Restamp, null);
        }

        if (phoenixMarkers && marker?.Origin != TargetMarkerOrigin.Adopted)
        {
            throw Refused(TargetDatabaseRefusalReasons.PhoenixMarkers, "phoenix_table");
        }

        if (marker is null)
        {
            if (adoptedTablesPresent)
            {
                throw Refused(TargetDatabaseRefusalReasons.AdoptedTablesUnmarked, "adopted_table");
            }

            return policy switch
            {
                TargetGuardPolicy.Web => new TargetGuardOutcome(
                    identity,
                    null,
                    TargetMigrationIntent.Verify,
                    MarkerMissingPendingReason),
                TargetGuardPolicy.Migrate => new TargetGuardOutcome(
                    identity,
                    null,
                    TargetMigrationIntent.Create,
                    null),
                _ => throw Refused(TargetDatabaseRefusalReasons.MarkerMissing, "marker")
            };
        }

        if (marker.Identity != identity)
        {
            throw Refused(TargetDatabaseRefusalReasons.MarkerMismatch, "marker");
        }

        return new TargetGuardOutcome(identity, marker, TargetMigrationIntent.Verify, null);
    }

    /// <summary>
    /// The opt-in session check, run after the <c>migrate</c> advisory lock is held:
    /// refuses while any other client session, or any session whose backend type this
    /// role cannot see, is connected to the database.
    /// </summary>
    public static async Task RequireNoOtherSessionsAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var others = await ScalarAsync<long>(
            connection,
            null,
            OtherSessionsSql,
            null,
            cancellationToken);
        if (others > 0)
        {
            throw Refused(TargetDatabaseRefusalReasons.DatabaseBusy, "session");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_inspection.IsValueCreated)
        {
            await _inspection.Value.DisposeAsync();
        }

        GC.SuppressFinalize(this);
    }

    private async Task RefuseLegacyDatabaseAsync(
        TargetDatabaseIdentity platformIdentity,
        string platformConnectionString,
        CancellationToken cancellationToken)
    {
        var legacyConnections = new List<(string Name, string ConnectionString, NpgsqlDataSource DataSource)>();

        if (PersistenceConfiguration.GetLegacyCatalogConnectionString(configuration) is { } catalog &&
            !string.IsNullOrWhiteSpace(catalog) &&
            legacyCatalog.DataSource is { } catalogSource)
        {
            legacyConnections.Add((PersistenceConfiguration.LegacyCatalogConnectionName, catalog, catalogSource));
        }

        if (PersistenceConfiguration.GetLegacyIdentityInspectionConnectionString(configuration) is { } inspection &&
            !string.IsNullOrWhiteSpace(inspection))
        {
            legacyConnections.Add((
                PersistenceConfiguration.LegacyIdentityInspectionConnectionName,
                inspection,
                _inspection.Value.GetRequiredDataSource()));
        }

        foreach (var (name, connectionString, dataSource) in legacyConnections)
        {
            var legacyIdentity = await TryReadLegacyIdentityAsync(dataSource, cancellationToken);
            if (legacyIdentity is not null)
            {
                if (legacyIdentity == platformIdentity)
                {
                    throw Refused(TargetDatabaseRefusalReasons.LegacyDatabase, "connection");
                }

                continue;
            }

            WarnFallbackOnce(name);
            if (SameConnectionName(platformConnectionString, connectionString))
            {
                throw Refused(TargetDatabaseRefusalReasons.LegacyDatabase, "connection");
            }
        }
    }

    private static async Task<TargetDatabaseIdentity?> TryReadLegacyIdentityAsync(
        NpgsqlDataSource dataSource,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
            return await TargetDatabaseIdentity.TryReadAsync(
                new ReadOnlyStatementExecutor(connection, null),
                cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is NpgsqlException or TimeoutException or InvalidOperationException)
        {
            // Unreachable, or the role cannot run pg_control_system(): fall back to names.
            return null;
        }
    }

    private void WarnFallbackOnce(string connectionName)
    {
        bool first;
        lock (_fallbackWarned)
        {
            first = _fallbackWarned.Add(connectionName);
        }

        if (first)
        {
            TargetDiagnosticEvents.TargetDatabaseGuardFallback(logger, connectionName);
        }
    }

    /// <summary>
    /// The fallback rule: normalized host list, port, and database name are equal.
    /// </summary>
    internal static bool SameConnectionName(string platform, string legacy)
    {
        var left = new NpgsqlConnectionStringBuilder(platform);
        var right = new NpgsqlConnectionStringBuilder(legacy);

        return NormalizeHosts(left.Host) == NormalizeHosts(right.Host) &&
               left.Port == right.Port &&
               string.Equals(
                   left.Database?.Trim(),
                   right.Database?.Trim(),
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeHosts(string? hosts)
    {
        return string.Join(
            ',',
            (hosts ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static host => host.ToLowerInvariant())
                .Order(StringComparer.Ordinal));
    }

    private static void RequireOptInMatches(
        TargetDatabaseIdentity optIn,
        TargetDatabaseIdentity identity)
    {
        if (optIn != identity)
        {
            throw Refused(TargetDatabaseRefusalReasons.OptInMismatch, "opt_in");
        }
    }

    private static TargetDatabaseRefusedException Refused(string reason, string objectClass)
    {
        return new TargetDatabaseRefusedException(reason, objectClass);
    }

    private static async Task<T> ScalarAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        Action<NpgsqlCommand>? bind,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        bind?.Invoke(command);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
