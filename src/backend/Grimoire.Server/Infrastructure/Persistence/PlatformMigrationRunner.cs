using System.Diagnostics;
using System.Text.RegularExpressions;
using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Infrastructure.Persistence;

public sealed partial class PlatformMigrationRunner(
    IConfiguration configuration,
    ILogger<PlatformMigrationRunner> logger) : IPlatformMigrationRunner
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var webRole = ValidateWebRole(PersistenceConfiguration.GetPlatformWebRole(configuration));
        var options = new DbContextOptionsBuilder<PlatformDbContext>();
        PlatformDbContextOptions.Configure(
            options,
            PersistenceConfiguration.GetRequiredPlatformMigrationsConnectionString(configuration));

        await using var context = new PlatformDbContext(options.Options);
        await context.Database.MigrateAsync(cancellationToken);

        TargetDiagnosticEvents.PlatformMigrationCompleted(logger);

        if (webRole is null)
        {
            TargetDiagnosticEvents.PlatformWebRoleNotConfigured(logger);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        await GrantWebPrivilegesAsync(context, webRole, cancellationToken);
        TargetDiagnosticEvents.PlatformWebPrivilegesGranted(
            logger,
            webRole,
            stopwatch.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    /// Inside one transaction, run as the schema owner: revoke everything the web role
    /// holds in the platform schema, grant schema USAGE, SELECT/INSERT/UPDATE/DELETE on
    /// every platform table, and USAGE/SELECT on every platform sequence, then take
    /// INSERT/UPDATE/DELETE on the migration history back. The result is checked before
    /// commit: the web role must not write the history, be a superuser, bypass row-level
    /// security, be a member of the migration role, hold CREATE on the platform schema
    /// (for example through PUBLIC or another role), or own the schema or any relation,
    /// type, or routine in it. Any violation throws and rolls the whole grant back. Re-running converges on
    /// the same privileges.
    /// </summary>
    private static async Task GrantWebPrivilegesAsync(
        PlatformDbContext context,
        string webRole,
        CancellationToken cancellationToken)
    {
        // The role name passed validation as a lower-case PostgreSQL identifier,
        // so double-quoting it here is exact and cannot change the statement.
        var role = $"\"{webRole}\"";
        var schema = $"\"{PlatformDbContext.SchemaName}\"";
        var history = $"{schema}.\"{PlatformDbContext.MigrationsHistoryTableName}\"";

        await using var transaction =
            await context.Database.BeginTransactionAsync(cancellationToken);

        var isCurrentUser = await context.Database
            .SqlQuery<bool>($"SELECT current_user = {webRole} AS \"Value\"")
            .SingleAsync(cancellationToken);
        if (isCurrentUser)
        {
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} must name a role other than the migration role.");
        }

        var grants = $"""
            REVOKE ALL ON SCHEMA {schema} FROM {role};
            REVOKE ALL ON ALL TABLES IN SCHEMA {schema} FROM {role};
            REVOKE ALL ON ALL SEQUENCES IN SCHEMA {schema} FROM {role};
            GRANT USAGE ON SCHEMA {schema} TO {role};
            GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA {schema} TO {role};
            GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA {schema} TO {role};
            REVOKE INSERT, UPDATE, DELETE ON TABLE {history} FROM {role};
            """;
        await context.Database.ExecuteSqlRawAsync(grants, cancellationToken);

        var historyName = $"{PlatformDbContext.SchemaName}.{PlatformDbContext.MigrationsHistoryTableName}";
        var schemaName = PlatformDbContext.SchemaName;
        var facts = await context.Database
            .SqlQuery<WebRoleFacts>($"""
                SELECT
                    has_table_privilege(role_value.oid, {historyName}::regclass, 'INSERT,UPDATE,DELETE,TRUNCATE')
                        AS "HistoryWritable",
                    role_value.rolsuper AS "IsSuperuser",
                    role_value.rolbypassrls AS "BypassesRowSecurity",
                    pg_has_role(role_value.oid, current_user, 'MEMBER') AS "IsMigratorMember",
                    has_schema_privilege(role_value.oid, {schemaName}, 'CREATE')
                        AS "CanCreateInSchema",
                    EXISTS (
                        SELECT 1
                        FROM pg_catalog.pg_namespace AS namespace
                        WHERE namespace.nspname = {schemaName}
                          AND (
                              namespace.nspowner = role_value.oid
                              OR EXISTS (
                                  SELECT 1
                                  FROM pg_catalog.pg_class AS relation
                                  WHERE relation.relnamespace = namespace.oid
                                    AND relation.relowner = role_value.oid)
                              OR EXISTS (
                                  SELECT 1
                                  FROM pg_catalog.pg_type AS type_value
                                  WHERE type_value.typnamespace = namespace.oid
                                    AND type_value.typowner = role_value.oid)
                              OR EXISTS (
                                  SELECT 1
                                  FROM pg_catalog.pg_proc AS routine
                                  WHERE routine.pronamespace = namespace.oid
                                    AND routine.proowner = role_value.oid)))
                        AS "OwnsSchemaObject"
                FROM pg_catalog.pg_roles AS role_value
                WHERE role_value.rolname = {webRole}
                """)
            .SingleAsync(cancellationToken);

        var violations = facts.Violations();
        if (violations.Count > 0)
        {
            // Disposing the uncommitted transaction rolls back every grant above.
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} role is unsafe for the web connection: " +
                string.Join(", ", violations) + ".");
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static string? ValidateWebRole(string? webRole)
    {
        if (webRole is null)
        {
            return null;
        }

        if (!RoleNamePattern().IsMatch(webRole) ||
            webRole.StartsWith("pg_", StringComparison.Ordinal) ||
            webRole is "public")
        {
            throw new InvalidOperationException(
                $"{PersistenceConfiguration.PlatformWebRoleKey} must be a lower-case PostgreSQL role name of letters, digits, and underscores.");
        }

        return webRole;
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex RoleNamePattern();

    private sealed class WebRoleFacts
    {
        public bool HistoryWritable { get; init; }

        public bool IsSuperuser { get; init; }

        public bool BypassesRowSecurity { get; init; }

        public bool IsMigratorMember { get; init; }

        public bool CanCreateInSchema { get; init; }

        public bool OwnsSchemaObject { get; init; }

        public List<string> Violations()
        {
            var violations = new List<string>();
            if (HistoryWritable)
            {
                violations.Add("it can write the migration history");
            }

            if (IsSuperuser)
            {
                violations.Add("it is a superuser");
            }

            if (BypassesRowSecurity)
            {
                violations.Add("it bypasses row-level security");
            }

            if (IsMigratorMember)
            {
                violations.Add("it is a member of the migration role");
            }

            if (CanCreateInSchema)
            {
                violations.Add("it can create objects in the platform schema");
            }

            if (OwnsSchemaObject)
            {
                violations.Add("it owns the platform schema or an object in it");
            }

            return violations;
        }
    }
}
