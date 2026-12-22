using System.Diagnostics;
using System.Text.RegularExpressions;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Infrastructure.Persistence;

/// <summary>
/// <c>migrate</c>. Before step 1 it requires the migration connection
/// and then the web role. It opens one dedicated, non-pooled migration-role connection,
/// takes the session advisory lock on it, and keeps it open for the whole run, so
/// concurrent runs serialize. A run that succeeds releases the lock before it returns.
/// On that connection it runs, in order:
/// <list type="number">
/// <item>the database guard, plus the re-stamp session check, then each step's
/// read-only <see cref="IMigrationStep.PreflightAsync"/>;</item>
/// <item>platform migrations (on the platform context's own connection), then ensures a
/// Data Protection key exists;</item>
/// <item>every <see cref="IMigrationStep"/> in <see cref="MigrationStepOrder"/>
/// order: the identity shape, identity migrations, credentials, clients, the
/// Operations migrations, and the catalog shape;</item>
/// <item>the web-role grants, platform first and then each step's;</item>
/// <item>the post-grant fact check, which rolls the grants back on any violation.</item>
/// </list>
/// </summary>
public sealed partial class PlatformMigrationRunner(
    IConfiguration configuration,
    IEnumerable<OwnedTable> ownedTables,
    ReadinessGate gate,
    IDbContextFactory<PlatformDbContext> platformContexts,
    PlatformDataProtectionKeyRing keyRing,
    IEnumerable<IMigrationStep> steps,
    ILogger<PlatformMigrationRunner> logger) : IPlatformMigrationRunner
{
    /// <summary>
    /// The <c>migrate</c> advisory lock key ("Grimoire" in ASCII). <c>migrate</c> holds
    /// it as a session lock; a web readiness pass probes it with
    /// <c>pg_try_advisory_xact_lock_shared</c>.
    /// </summary>
    public const long MigrationLockKey = 0x4772696D6F697265;

    public const string ApplicationName = "grimoire-migrate";

    private readonly IMigrationStep[] _steps = [.. steps.OrderBy(static step => step.Order)];

    private readonly string[] _ownedTables = [.. ownedTables
        .Select(static table => table.QualifiedName)
        .Distinct(StringComparer.Ordinal)
        .Order(StringComparer.Ordinal)];

    public async Task RunAsync(MigrationArguments arguments, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.PrintIdentity)
        {
            throw new InvalidOperationException("The identity preflight is not a migration run.");
        }

        var connectionString =
            PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(configuration);
        var webRole = ValidateWebRole(PersistenceConfiguration.GetRequiredPlatformWebRole(configuration));

        await using var lockConnection = new NpgsqlConnection(DedicatedConnectionString(connectionString));
        await lockConnection.OpenAsync(cancellationToken);
        await ExecuteAsync(
            lockConnection,
            null,
            "SELECT pg_advisory_lock(@key)",
            command =>
            {
                command.Parameters.AddWithValue("key", MigrationLockKey);

                // Unbounded on purpose: a second run queues behind the first for as long
                // as that run takes, instead of failing at the default 30-second command
                // timeout. Waiting writes nothing, so stopping a queued run is safe.
                command.CommandTimeout = 0;
            },
            cancellationToken);

        MigrationRun run;
        try
        {
            // Step 1: the guard, then the re-stamp session check, before any DDL or DML.
            var outcome = await DatabaseGuard.EvaluateAsync(
                lockConnection,
                null,
                GuardPolicy.Migrate,
                arguments,
                cancellationToken);
            if (arguments.RestampDatabaseMarker is not null)
            {
                await DatabaseGuard.RequireNoOtherSessionsAsync(lockConnection, cancellationToken);
            }

            run = new MigrationRun(lockConnection, outcome.Identity, outcome.Marker, outcome.Intent);

            // Each step's read-only preflight (the marker's manifest version and the
            // identity shape), so a run a step would refuse changes nothing.
            foreach (var step in _steps)
            {
                await step.PreflightAsync(run, cancellationToken);
            }
        }
        catch (DatabaseRefusedException refusal)
        {
            DiagnosticEvents.DatabaseRefused(logger, "migrate", refusal.Reason, refusal.ObjectClass);
            throw;
        }

        gate.Open();

        // Step 2: platform migrations, then the Data Protection key credentials need.
        await using (var context = await platformContexts.CreateDbContextAsync(cancellationToken))
        {
            await context.Database.MigrateAsync(cancellationToken);
        }

        DiagnosticEvents.PlatformMigrationCompleted(logger);
        keyRing.EnsureActiveKey();

        // Steps 3 to 6, contributed by features.
        try
        {
            foreach (var step in _steps)
            {
                await step.RunAsync(run, cancellationToken);
            }
        }
        catch (DatabaseRefusedException refusal)
        {
            DiagnosticEvents.DatabaseRefused(logger, "migrate", refusal.Reason, refusal.ObjectClass);
            throw;
        }

        if (run.Intent != MigrationIntent.Verify && !run.MarkerStamped)
        {
            throw new InvalidOperationException("No migration step stamped the database marker.");
        }

        if (run.MarkerStamped && run.Intent != MigrationIntent.Verify)
        {
            DiagnosticEvents.MarkerStamped(logger, run.Intent);
        }

        // Steps 7 and 8.
        var stopwatch = Stopwatch.StartNew();
        await GrantWebPrivilegesAsync(lockConnection, webRole, _steps, cancellationToken);
        DiagnosticEvents.PlatformWebPrivilegesGranted(
            logger,
            webRole,
            stopwatch.Elapsed.TotalMilliseconds);

        // Closing the connection also releases the lock, but only once the server has ended
        // the session, which can be after this method returns: a readiness pass right after a
        // finished run would still report migration_running. A failed run leaves it to the close.
        // The run is already committed, so a late cancellation must not fail it here.
        await ExecuteAsync(
            lockConnection,
            null,
            "SELECT pg_advisory_unlock(@key)",
            static command => command.Parameters.AddWithValue("key", MigrationLockKey),
            CancellationToken.None);
    }

    /// <summary>
    /// The platform grants: inside the grant transaction, as the schema owner, revoke
    /// everything the web role holds in the platform schema, grant schema USAGE,
    /// SELECT/INSERT/UPDATE/DELETE on every platform table, and USAGE/SELECT on every
    /// platform sequence, then take back INSERT/UPDATE/DELETE on the migration history,
    /// the marker, and the shape-version record, and UPDATE/DELETE on the Data
    /// Protection key ring.
    /// </summary>
    internal static IReadOnlyList<string> PlatformGrantStatements(string role)
    {
        const string schema = $"\"{PlatformDbContext.SchemaName}\"";
        const string history = $"{schema}.\"{PlatformDbContext.MigrationsHistoryTableName}\"";
        const string marker = $"{schema}.\"{DatabaseMarker.TableName}\"";
        const string keys = $"{schema}.\"{PlatformDataProtectionKey.TableName}\"";
        const string shapeVersions = $"{schema}.\"{ShapeVersion.TableName}\"";

        return
        [
            $"REVOKE ALL ON SCHEMA {schema} FROM {role}",
            $"REVOKE ALL ON ALL TABLES IN SCHEMA {schema} FROM {role}",
            $"REVOKE ALL ON ALL SEQUENCES IN SCHEMA {schema} FROM {role}",
            $"GRANT USAGE ON SCHEMA {schema} TO {role}",
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {schema} TO {role}",
            $"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA {schema} TO {role}",
            $"REVOKE INSERT, UPDATE, DELETE ON TABLE {history} FROM {role}",
            $"REVOKE INSERT, UPDATE, DELETE ON TABLE {marker} FROM {role}",
            $"REVOKE INSERT, UPDATE, DELETE ON TABLE {shapeVersions} FROM {role}",
            $"REVOKE UPDATE, DELETE ON TABLE {keys} FROM {role}"
        ];
    }

    /// <summary>
    /// The platform facts. The web role must not be a superuser, bypass row-level
    /// security, be a member of the migration role, hold CREATE on the platform schema
    /// or <c>public</c> (for example through PUBLIC or another role), own the platform
    /// schema or any relation, type, or routine in it, write the platform migration
    /// history, the marker, or the shape-version record, update or delete Data
    /// Protection keys, hold <c>TRUNCATE</c> on any table, or hold any privilege on a
    /// <c>public</c> table no feature owns. It must hold every platform privilege the
    /// grants give.
    /// </summary>
    internal static IReadOnlyList<PrivilegeFact> PlatformFacts(IReadOnlyList<string> ownedTables)
    {
        const string schema = PlatformDbContext.SchemaName;
        const string history = $"{schema}.{PlatformDbContext.MigrationsHistoryTableName}";
        const string marker = $"{schema}.{DatabaseMarker.TableName}";
        const string keys = $"{schema}.{PlatformDataProtectionKey.TableName}";
        const string shapeVersions = $"{schema}.{ShapeVersion.TableName}";
        var owned = ownedTables.Count == 0
            ? "ARRAY[]::text[]"
            : "ARRAY[" + string.Join(", ", ownedTables.Select(static name => $"'{name}'")) + "]";

        return
        [
            new("it is a superuser",
                "(SELECT rolsuper FROM pg_catalog.pg_roles WHERE rolname = @role)"),
            new("it bypasses row-level security",
                "(SELECT rolbypassrls FROM pg_catalog.pg_roles WHERE rolname = @role)"),
            new("it is a member of the migration role",
                "pg_has_role(@role, current_user, 'MEMBER')"),
            new("it can create objects in the platform schema",
                $"has_schema_privilege(@role, '{schema}', 'CREATE')"),
            new("it can create objects in the public schema",
                "has_schema_privilege(@role, 'public', 'CREATE')"),
            new("it owns the platform schema or an object in it",
                $"""
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_namespace AS namespace
                    JOIN pg_catalog.pg_roles AS role_value ON role_value.rolname = @role
                    WHERE namespace.nspname = '{schema}'
                      AND (
                          namespace.nspowner = role_value.oid
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_class AS relation
                              WHERE relation.relnamespace = namespace.oid
                                AND relation.relowner = role_value.oid)
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_type AS type_value
                              WHERE type_value.typnamespace = namespace.oid
                                AND type_value.typowner = role_value.oid)
                          OR EXISTS (
                              SELECT 1 FROM pg_catalog.pg_proc AS routine
                              WHERE routine.pronamespace = namespace.oid
                                AND routine.proowner = role_value.oid)))
                """),
            new("it can write the migration history",
                PrivilegeFact.CanWrite(history, "INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "INSERT,UPDATE,REFERENCES")),
            new("it can write the database marker",
                PrivilegeFact.CanWrite(marker, "INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "INSERT,UPDATE,REFERENCES")),
            new("it can update or delete Data Protection keys",
                PrivilegeFact.CanWrite(keys, "UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "UPDATE,REFERENCES")),
            new("it can write the shape-version record",
                PrivilegeFact.CanWrite(shapeVersions, "INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "INSERT,UPDATE,REFERENCES")),
            new("it can truncate a table",
                """
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_class AS relation
                    JOIN pg_catalog.pg_namespace AS namespace
                      ON namespace.oid = relation.relnamespace
                    WHERE relation.relkind IN ('r', 'p')
                      AND namespace.nspname <> 'information_schema'
                      AND left(namespace.nspname, 3) <> 'pg_'
                      AND has_table_privilege(@role, relation.oid, 'TRUNCATE'))
                """),
            new("it holds a privilege on an unowned public table",
                $"""
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_class AS relation
                    JOIN pg_catalog.pg_namespace AS namespace
                      ON namespace.oid = relation.relnamespace
                    WHERE namespace.nspname = 'public'
                      AND relation.relkind IN ('r', 'p', 'v', 'm', 'f')
                      AND NOT (namespace.nspname || '.' || relation.relname = ANY ({owned}))
                      AND (has_table_privilege(@role, relation.oid, 'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                           OR has_any_column_privilege(@role, relation.oid, 'SELECT,INSERT,UPDATE,REFERENCES')))
                """),
            new("it lacks USAGE on the platform schema",
                $"NOT has_schema_privilege(@role, '{schema}', 'USAGE')"),
            new("it lacks SELECT on the platform migration history",
                $"NOT has_table_privilege(@role, '{history}', 'SELECT')"),
            new("it lacks SELECT on the database marker",
                $"NOT has_table_privilege(@role, '{marker}', 'SELECT')"),
            new("it lacks SELECT or INSERT on Data Protection keys",
                $"NOT (has_table_privilege(@role, '{keys}', 'SELECT') AND has_table_privilege(@role, '{keys}', 'INSERT'))"),
            new("it lacks USAGE on the Data Protection key sequence",
                $"NOT has_sequence_privilege(@role, pg_catalog.pg_get_serial_sequence('{keys}', 'id'), 'USAGE')"),
            new("it lacks SELECT on the shape-version record",
                $"NOT has_table_privilege(@role, '{shapeVersions}', 'SELECT')")
        ];
    }

    /// <summary>
    /// Steps 7 and 8 in one transaction on the lock connection: every grant statement,
    /// then every fact. Any violation throws before commit, so disposing the uncommitted
    /// transaction rolls back every grant. Re-running converges on the same privileges.
    /// </summary>
    internal async Task GrantWebPrivilegesAsync(
        NpgsqlConnection connection,
        string webRole,
        IReadOnlyList<IMigrationStep> grantSteps,
        CancellationToken cancellationToken)
    {
        // The role name passed validation as a lower-case PostgreSQL identifier,
        // so double-quoting it here is exact and cannot change the statement.
        var role = $"\"{webRole}\"";

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var isCurrentUser = await ScalarAsync<bool>(
            connection,
            transaction,
            "SELECT current_user = @role",
            command => command.Parameters.AddWithValue("role", NpgsqlDbType.Name, webRole),
            cancellationToken);
        if (isCurrentUser)
        {
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} must name a role other than the migration role.");
        }

        var roleExists = await ScalarAsync<bool>(
            connection,
            transaction,
            "SELECT EXISTS (SELECT 1 FROM pg_catalog.pg_roles WHERE rolname = @role)",
            command => command.Parameters.AddWithValue("role", NpgsqlDbType.Name, webRole),
            cancellationToken);
        if (!roleExists)
        {
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} names a role that does not exist.");
        }

        IEnumerable<string> statements = PlatformGrantStatements(role);
        foreach (var step in grantSteps)
        {
            statements = statements.Concat(step.GrantStatements(role));
        }

        foreach (var statement in statements)
        {
            await ExecuteAsync(connection, transaction, statement, null, cancellationToken);
        }

        var violations = await FindViolationsAsync(
            connection,
            transaction,
            webRole,
            grantSteps,
            cancellationToken);
        if (violations.Count > 0)
        {
            // Disposing the uncommitted transaction rolls back every grant above.
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} role is unsafe for the web connection: " +
                string.Join(", ", violations) + ".");
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Evaluates every platform and step fact for the web role.</summary>
    internal async Task<IReadOnlyList<string>> FindViolationsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string webRole,
        IReadOnlyList<IMigrationStep> factSteps,
        CancellationToken cancellationToken)
    {
        var facts = PlatformFacts(_ownedTables).Concat(StepPrivilegeFacts(factSteps));
        var violations = new List<string>();

        foreach (var fact in facts)
        {
            var violated = await ScalarAsync<bool?>(
                connection,
                transaction,
                $"SELECT ({fact.ViolationSql})",
                command => command.Parameters.AddWithValue("role", NpgsqlDbType.Name, webRole),
                cancellationToken);

            // A fact that cannot be evaluated (NULL) fails closed.
            if (violated is not false)
            {
                violations.Add(fact.Violation);
            }
        }

        return violations;
    }

    /// <summary>
    /// The facts of <paramref name="factSteps"/>, each asked with the order of every
    /// registered step, so a step can depend on which other steps are registered
    /// without resolving them.
    /// </summary>
    internal IReadOnlyList<PrivilegeFact> StepPrivilegeFacts(IEnumerable<IMigrationStep> factSteps)
    {
        IReadOnlySet<int> registeredOrders = _steps.Select(static step => step.Order).ToHashSet();

        return [.. factSteps.SelectMany(step => step.PrivilegeFactsFor(registeredOrders))];
    }

    internal IReadOnlyList<IMigrationStep> Steps => _steps;

    /// <summary>
    /// The lock connection stays outside the pool: a pooled connection would lose the
    /// session lock when the pool resets it, and idle pooled connections would count as
    /// other sessions in the re-stamp session check.
    /// </summary>
    private static string DedicatedConnectionString(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = false,
            Multiplexing = false,
            ApplicationName = ApplicationName
        };

        return builder.ConnectionString;
    }

    private static string ValidateWebRole(string webRole)
    {
        if (!RoleNamePattern().IsMatch(webRole) ||
            webRole.StartsWith("pg_", StringComparison.Ordinal) ||
            webRole is "public")
        {
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} must be a lower-case PostgreSQL role name of letters, digits, and underscores.");
        }

        return webRole;
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        Action<NpgsqlCommand>? bind,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        bind?.Invoke(command);
        await command.ExecuteNonQueryAsync(cancellationToken);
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
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value is DBNull or null ? default! : (T)value;
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex RoleNamePattern();
}
