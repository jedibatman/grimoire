using Npgsql;

namespace Grimoire.Server.Infrastructure.Persistence.Database;

/// <summary>How strictly the guard treats a database without a marker.</summary>
public enum GuardPolicy
{
    /// <summary><c>web</c>: an empty unmarked database is pending, not refused.</summary>
    Web,

    /// <summary><c>migrate</c>: an empty unmarked database is created; a superuser role is refused.</summary>
    Migrate,

    /// <summary>A writing one-shot mode: a missing marker is refused.</summary>
    MarkedWriter,

    /// <summary>
    /// A read-only one-shot mode: a missing marker is refused, as for a writer, and every
    /// database session of the mode starts read-only (<c>default_transaction_read_only</c>), so
    /// PostgreSQL refuses a write unless code explicitly opens a read-write transaction.
    /// </summary>
    MarkedReader
}

/// <summary>
/// The one list of runtime modes and the guard policy each runs. Every mode that opens
/// the application database (<c>ConnectionStrings:Platform</c>, or
/// <c>ConnectionStrings:PlatformMigrations</c> for <c>migrate</c>) runs the guard before
/// any DDL or DML; a mode that opens neither is exempt and maps to <c>null</c>. Web and
/// <c>migrate</c> pass their policy to the guard directly; <see cref="OneShotGuard"/>
/// looks a one-shot mode up here and throws for a mode missing from the list, and
/// <c>EveryDeclaredModeIsInThePolicyTable</c> fails the build's tests for one.
/// </summary>
public static class DatabaseGuardModes
{
    public static GuardPolicy? PolicyFor(RuntimeMode mode)
    {
        return mode switch
        {
            RuntimeMode.Web => GuardPolicy.Web,
            RuntimeMode.Migrate => GuardPolicy.Migrate,
            RuntimeMode.PromoteAdmin => GuardPolicy.MarkedWriter,

            // Writes the product tier on public.users as the web role.
            RuntimeMode.GrantAnalytics => GuardPolicy.MarkedWriter,

            // Writes the catalog and its import audits as the web role.
            RuntimeMode.CatalogBootstrap => GuardPolicy.MarkedWriter,

            // Each writes job rows (an enqueue, a retry, or a cancel) as the web role.
            RuntimeMode.CatalogSync => GuardPolicy.MarkedWriter,
            RuntimeMode.Jobs => GuardPolicy.MarkedWriter,

            // Each writes ruleset or banlist rows as the web role.
            RuntimeMode.RulesIngest => GuardPolicy.MarkedWriter,
            RuntimeMode.BanlistIngest => GuardPolicy.MarkedWriter,

            // Reads decks, the catalog, rulesets, and banlists as the web role, and writes nothing.
            RuntimeMode.PlaytestCoverage => GuardPolicy.MarkedReader,

            // The worker follows web: its own readiness monitor opens its gate.
            RuntimeMode.Worker => GuardPolicy.Web,

            // A host-only command that writes files and resolves no database.
            RuntimeMode.CatalogSeedRefresh => null,
            _ => throw new InvalidOperationException("The runtime mode has no database guard policy.")
        };
    }
}

/// <summary>What the guard found on a database it accepted.</summary>
public sealed record GuardOutcome(
    DatabaseIdentity Identity,
    DatabaseMarkerState? Marker,
    MigrationIntent Intent,
    string? PendingReason)
{
    public bool IsPending => PendingReason is not null;
}

/// <summary>
/// The database guard. It reads only <c>pg_catalog</c>, server functions,
/// <c>pg_stat_activity</c>, and the marker row, so a refused run writes nothing. It
/// refuses a database whose marker is missing (except where the policy creates or
/// waits), whose <c>public</c> schema has a relation but no marker, or whose marker names
/// another server identity or database (except in a re-stamp run); <c>migrate</c> also
/// refuses a superuser role. Refusals throw <see cref="DatabaseRefusedException"/>
/// with a fixed reason and object class.
/// </summary>
public static class DatabaseGuard
{
    /// <summary>The marker is missing on a database whose <c>public</c> schema has no relation.</summary>
    public const string MarkerMissingPendingReason = DatabaseRefusalReasons.MarkerMissing;

    /// <summary>
    /// Whether <c>public</c> holds a relation: a table, partitioned table, view,
    /// materialized view, sequence, or foreign table. The identity step repeats it inside
    /// its create transaction.
    /// </summary>
    internal const string PublicRelationsSql = """
        SELECT EXISTS (
            SELECT 1
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace
              ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'public'
              AND relation.relkind IN ('r', 'p', 'v', 'm', 'S', 'f'))
        """;

    private const string SuperuserSql = """
        SELECT coalesce(bool_or(rolsuper), true)
        FROM pg_catalog.pg_roles
        WHERE rolname IN (current_user, session_user)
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

    /// <summary>Runs every guard rule against <paramref name="connection"/>.</summary>
    public static async Task<GuardOutcome> EvaluateAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        GuardPolicy policy,
        MigrationArguments arguments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(arguments);

        if (policy != GuardPolicy.Migrate && arguments.RestampDatabaseMarker is not null)
        {
            throw new InvalidOperationException("Only migrate takes a re-stamp.");
        }

        var identity = await DatabaseIdentity.TryReadAsync(connection, transaction, cancellationToken)
            ?? throw Refused(DatabaseRefusalReasons.IdentityUnreadable, "server_identity");

        if (policy == GuardPolicy.Migrate &&
            await ScalarAsync<bool>(connection, transaction, SuperuserSql, cancellationToken))
        {
            throw Refused(DatabaseRefusalReasons.MigrationRoleSuperuser, "role");
        }

        var marker = await DatabaseMarkerStore.ReadAsync(connection, transaction, cancellationToken);

        if (arguments.RestampDatabaseMarker is { } restamp)
        {
            if (marker is null)
            {
                throw Refused(DatabaseRefusalReasons.RestampMarkerMissing, "marker");
            }

            if (restamp != identity)
            {
                throw Refused(DatabaseRefusalReasons.RestampIdentityMismatch, "restamp");
            }

            return new GuardOutcome(identity, marker, MigrationIntent.Restamp, null);
        }

        if (marker is null)
        {
            if (await ScalarAsync<bool>(connection, transaction, PublicRelationsSql, cancellationToken))
            {
                throw Refused(DatabaseRefusalReasons.UnmarkedPublicSchema, "public_schema");
            }

            return policy switch
            {
                GuardPolicy.Web => new GuardOutcome(
                    identity,
                    null,
                    MigrationIntent.Verify,
                    MarkerMissingPendingReason),
                GuardPolicy.Migrate => new GuardOutcome(
                    identity,
                    null,
                    MigrationIntent.Create,
                    null),
                _ => throw Refused(DatabaseRefusalReasons.MarkerMissing, "marker")
            };
        }

        if (marker.Identity != identity)
        {
            throw Refused(DatabaseRefusalReasons.MarkerMismatch, "marker");
        }

        return new GuardOutcome(identity, marker, MigrationIntent.Verify, null);
    }

    /// <summary>
    /// The re-stamp session check, run after the <c>migrate</c> advisory lock is held:
    /// refuses while any other client session, or any session whose backend type this
    /// role cannot see, is connected to the database.
    /// </summary>
    public static async Task RequireNoOtherSessionsAsync(
        NpgsqlConnection connection,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var others = await ScalarAsync<long>(connection, null, OtherSessionsSql, cancellationToken);
        if (others > 0)
        {
            throw Refused(DatabaseRefusalReasons.DatabaseBusy, "session");
        }
    }

    private static DatabaseRefusedException Refused(string reason, string objectClass)
    {
        return new DatabaseRefusedException(reason, objectClass);
    }

    private static async Task<T> ScalarAsync<T>(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }
}
