using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="TargetMigrationStepOrder.CatalogShape"/>
/// (design Decision 3). In one transaction on the lock connection it creates the v3
/// catalog shape on a database with none of the six tables, upgrades an adopted
/// Phoenix-shaped database by adding the target additions, or verifies v3 exactly;
/// then it compares the result with the manifest and stamps the <c>catalog</c> row of
/// <c>grimoire_platform.target_shape_versions</c>. Every refusal the database can
/// cause is decided by the read-only <see cref="PreflightAsync"/> too, so an adoption
/// run refuses before the identity step stamps the marker. Every path installs the two
/// extensions first, so a database missing one gains it rather than being refused. It
/// also owns the web-role grants and facts for the six tables.
/// </summary>
internal sealed class CatalogShapeStep(ILogger<CatalogShapeStep> logger) : ITargetMigrationStep
{
    /// <summary>The six tables are partial, mismatched, or not upgradable here.</summary>
    public const string ShapeMismatchReason = "target_catalog_shape_mismatch";

    /// <summary>The migration role does not own the tables, or cannot reference <c>oban_jobs</c>.</summary>
    public const string OwnershipReason = "target_catalog_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create or upgrade would add,
    /// or a standalone type has a table's name, so the step's DDL would fail part way.
    /// </summary>
    public const string NameCollisionReason = "target_catalog_name_collision";

    public const string NameCollisionObjectClass = "index";

    /// <summary>A standalone type in <c>public</c> already has a catalog table's name.</summary>
    public const string TypeCollisionObjectClass = "type";

    /// <summary>
    /// A catalog extension is missing and the migration role lacks <c>CREATE</c> on the
    /// database, so the step could not install it.
    /// </summary>
    public const string ExtensionPrivilegeReason = "target_catalog_extension_privilege";

    public const string ExtensionObjectClass = "extension";

    /// <summary>The step created the six tables.</summary>
    public const string OriginCreated = "created";

    /// <summary>The step upgraded an adopted Phoenix shape.</summary>
    public const string OriginUpgraded = "upgraded";

    private const string ShapeVersionsTable = "grimoire_platform.target_shape_versions";

    private const string TablesSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN (
              'catalog_imports', 'catalog_sets', 'catalog_oracle_cards', 'catalog_prints',
              'catalog_pricing_refreshes', 'catalog_refresh_signal_evaluations')
        """;

    private const string ObanJobsSql = """
        SELECT count(*)::integer,
               count(*) FILTER (
                   WHERE pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE')
                      OR pg_catalog.has_table_privilege(current_user, relation.oid, 'REFERENCES'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname = 'oban_jobs'
          AND relation.relkind IN ('r', 'p')
        """;

    /// <summary>Installed catalog extensions that live outside <c>public</c>.</summary>
    private const string MisplacedExtensionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_extension AS extension_value
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = extension_value.extnamespace
        WHERE extension_value.extname IN ('pg_trgm', 'fuzzystrmatch')
          AND namespace.nspname <> 'public'
        """;

    /// <summary>
    /// Catalog extensions not installed at all (a misplaced one is refused first), and
    /// whether the migration role may install one: <c>CREATE</c> on the database.
    /// </summary>
    private const string MissingExtensionsSql = """
        SELECT count(*)::integer,
               pg_catalog.has_database_privilege(current_user, pg_catalog.current_database(), 'CREATE')
        FROM (VALUES ('pg_trgm'), ('fuzzystrmatch')) AS wanted (name)
        WHERE NOT EXISTS (
            SELECT 1 FROM pg_catalog.pg_extension AS extension_value
            WHERE extension_value.extname = wanted.name)
        """;

    /// <summary>
    /// Standalone types in <c>public</c> named like a catalog table. A composite type is a
    /// relation's row type, which the table count already sees by name.
    /// </summary>
    private const string TypeCollisionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_type AS type_value
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = type_value.typnamespace
        WHERE namespace.nspname = 'public'
          AND type_value.typtype <> 'c'
          AND type_value.typname IN (
              'catalog_imports', 'catalog_sets', 'catalog_oracle_cards', 'catalog_prints',
              'catalog_pricing_refreshes', 'catalog_refresh_signal_evaluations')
        """;

    /// <summary>Relations in <c>public</c> that already hold one of <c>@names</c>.</summary>
    private const string NameCollisionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.unnest(@names) AS wanted (name)
        WHERE pg_catalog.to_regclass(pg_catalog.quote_ident('public') || '.' || pg_catalog.quote_ident(wanted.name)) IS NOT NULL
        """;

    private const string ShapeVersionSql = $"""
        SELECT manifest_version
        FROM {ShapeVersionsTable}
        WHERE shape = @shape
        """;

    private const string StampSql = $"""
        INSERT INTO {ShapeVersionsTable} (shape, manifest_version, origin, stamped_at)
        VALUES (@shape, @version, @origin, now())
        ON CONFLICT (shape) DO UPDATE
        SET manifest_version = excluded.manifest_version,
            origin = excluded.origin,
            stamped_at = excluded.stamped_at
        """;

    /// <summary>A verify run's restamp: the version moves on and the recorded origin stays.</summary>
    private const string RestampSql = $"""
        INSERT INTO {ShapeVersionsTable} (shape, manifest_version, origin, stamped_at)
        VALUES (@shape, @version, @origin, now())
        ON CONFLICT (shape) DO UPDATE
        SET manifest_version = excluded.manifest_version,
            stamped_at = excluded.stamped_at
        """;

    public int Order => TargetMigrationStepOrder.CatalogShape;

    public async Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            await PlanAsync(new ReadOnlyStatementExecutor(run.LockConnection, null), run, cancellationToken);
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            TargetDiagnosticEvents.CatalogShapeRefused(logger, refusal.Reason, refusal.ObjectClass, CatalogShape.ManifestVersion);
            throw;
        }
    }

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            await ApplyAsync(run, cancellationToken);
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            TargetDiagnosticEvents.CatalogShapeRefused(logger, refusal.Reason, refusal.ObjectClass, CatalogShape.ManifestVersion);
            throw;
        }
    }

    private static async Task ApplyAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var plan = await PlanAsync(reader, run, cancellationToken);

        // Every path: a database whose tables match may still lack an extension.
        await ExecuteAsync(run.LockConnection, transaction, CatalogShapeDdl.ExtensionsSql, cancellationToken);
        switch (plan.Action)
        {
            case CatalogShapeAction.Create:
                await ExecuteAsync(run.LockConnection, transaction, CatalogShapeDdl.CreatePhoenixShapeSql, cancellationToken);
                if (plan.ObanJobsExists)
                {
                    await ExecuteAsync(run.LockConnection, transaction, CatalogShapeDdl.ObanForeignKeysSql, cancellationToken);
                }

                await ExecuteAsync(run.LockConnection, transaction, CatalogShapeDdl.TargetAdditionsSql, cancellationToken);
                break;
            case CatalogShapeAction.Upgrade:
                await ExecuteAsync(run.LockConnection, transaction, CatalogShapeDdl.TargetAdditionsSql, cancellationToken);
                break;
            case CatalogShapeAction.Verify:
                break;
            default:
                throw new InvalidOperationException("Unknown catalog shape action.");
        }

        var comparison = await CatalogShape.CompareAsync(reader, plan.ObanJobsExists, cancellationToken);
        if (!comparison.MatchesCurrent)
        {
            throw new TargetDatabaseRefusedException(ShapeMismatchReason, comparison.CurrentMismatch!);
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", CatalogShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A verify run keeps the origin a row records. With no row, it records the origin
        // the database's own history implies: a created database holds only a shape this
        // step created, and an adopted one normally reached v3 by the upgrade.
        var origin = plan.Action switch
        {
            CatalogShapeAction.Create => OriginCreated,
            CatalogShapeAction.Upgrade => OriginUpgraded,
            _ => plan.Adopted ? OriginUpgraded : OriginCreated
        };

        // A verify run that finds the current row writes nothing.
        if (plan.Action != CatalogShapeAction.Verify ||
            stamped.Count == 0 ||
            stamped[0] != CatalogShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(
                plan.Action == CatalogShapeAction.Verify ? RestampSql : StampSql,
                run.LockConnection,
                transaction);
            stamp.Parameters.AddWithValue("shape", CatalogShape.ShapeName);
            stamp.Parameters.AddWithValue("version", CatalogShape.ManifestVersion);
            stamp.Parameters.AddWithValue("origin", origin);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone, refusing a partial table set,
    /// tables the migration role does not own, an <c>oban_jobs</c> it can neither own nor
    /// reference, a catalog extension outside <c>public</c>, a full set that matches
    /// neither form (or the Phoenix form on a database that is not adopted), and another
    /// relation holding the name of an index the create or upgrade would add (or, on
    /// create, a standalone type holding a table's name). A missing extension is not a
    /// mismatch: every path installs it, so only a role without <c>CREATE</c> on the
    /// database is refused for one.
    /// </summary>
    internal static async Task<CatalogShapePlan> PlanAsync(
        ReadOnlyStatementExecutor reader,
        TargetMigrationRun run,
        CancellationToken cancellationToken)
    {
        var (existing, notOwned) = await reader.QuerySingleAsync(
            TablesSql,
            static row => (row.GetInt32(0), row.GetInt32(1)),
            cancellationToken);
        if (existing is > 0 and < 6)
        {
            throw new TargetDatabaseRefusedException(ShapeMismatchReason, "table");
        }

        if (notOwned > 0)
        {
            throw new TargetDatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        var (obanJobs, obanReferenceable) = await reader.QuerySingleAsync(
            ObanJobsSql,
            static row => (row.GetInt32(0), row.GetInt32(1)),
            cancellationToken);
        var obanJobsExists = obanJobs > 0;
        if (obanJobsExists && obanReferenceable == 0)
        {
            throw new TargetDatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        var misplacedExtensions = await reader.QuerySingleAsync(
            MisplacedExtensionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (misplacedExtensions > 0)
        {
            throw new TargetDatabaseRefusedException(ShapeMismatchReason, "extension");
        }

        // Every path installs a missing extension, so a role that cannot is refused here,
        // before an adoption run's marker stamp, rather than part way through the run.
        var (missingExtensions, canCreate) = await reader.QuerySingleAsync(
            MissingExtensionsSql,
            static row => (row.GetInt32(0), row.GetBoolean(1)),
            cancellationToken);
        if (missingExtensions > 0 && !canCreate)
        {
            throw new TargetDatabaseRefusedException(ExtensionPrivilegeReason, ExtensionObjectClass);
        }

        var adopted = run.Intent == TargetMigrationIntent.Adopt ||
            run.Marker?.Origin == TargetMarkerOrigin.Adopted;
        if (existing == 0)
        {
            var typeCollisions = await reader.QuerySingleAsync(
                TypeCollisionsSql,
                static row => row.GetInt32(0),
                cancellationToken);
            if (typeCollisions > 0)
            {
                throw new TargetDatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
            }

            await RefuseNameCollisionsAsync(
                reader,
                CatalogShape.Manifest.Base.Indexes.Select(static index => index.Name),
                cancellationToken);
            return new CatalogShapePlan(CatalogShapeAction.Create, obanJobsExists, adopted);
        }

        var comparison = await CatalogShape.CompareAsync(
            reader,
            obanJobsExists,
            assumeExtensionsInstalled: missingExtensions > 0,
            cancellationToken);
        if (comparison.MatchesCurrent)
        {
            return new CatalogShapePlan(CatalogShapeAction.Verify, obanJobsExists, adopted);
        }

        if (comparison.MatchesPhoenix && adopted)
        {
            await RefuseNameCollisionsAsync(
                reader,
                CatalogShape.Manifest.TargetAdditions.Indexes.Select(static index => index.Name),
                cancellationToken);
            return new CatalogShapePlan(CatalogShapeAction.Upgrade, obanJobsExists, adopted);
        }

        // An adopted database may hold either form, so its refusal names the closer one's
        // difference; a created database may hold only v3.
        throw new TargetDatabaseRefusedException(
            ShapeMismatchReason,
            (adopted ? comparison.ClosestMismatch : comparison.CurrentMismatch)!);
    }

    /// <summary>
    /// <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c>, and <c>DELETE</c> on the six tables
    /// after revoking whatever the role held on them, and <c>TEMPORARY</c> on the target
    /// database for import staging. Schema <c>public</c> <c>USAGE</c> comes from the
    /// identity step, which runs first.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole)
    {
        var tables = string.Join(", ", CatalogShape.QualifiedTableNames);
        var role = quotedWebRole.Replace("'", "''", StringComparison.Ordinal);
        return
        [
            $"REVOKE ALL ON TABLE {tables} FROM {quotedWebRole}",
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {tables} TO {quotedWebRole}",
            $"""
            DO $grant$
            BEGIN
                EXECUTE pg_catalog.format('GRANT TEMPORARY ON DATABASE %I TO %s', pg_catalog.current_database(), '{role}');
            END
            $grant$
            """
        ];
    }

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; } = BuildFacts();

    private static List<TargetPrivilegeFact> BuildFacts()
    {
        var facts = new List<TargetPrivilegeFact>
        {
            new("it lacks TEMPORARY on the target database",
                "NOT has_database_privilege(@role, pg_catalog.current_database(), 'TEMPORARY')"),

            // CREATE on the database would let it make a schema and own DDL there.
            new("it can create schemas in the target database",
                "has_database_privilege(@role, pg_catalog.current_database(), 'CREATE')"),

            // Any membership can carry privileges the per-object facts do not name, so the
            // web role belongs to no role at all (PUBLIC is not a membership).
            new("it is a member of a role",
                """
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_auth_members AS membership
                    JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = membership.member
                    WHERE role_value.rolname = @role)
                """),
            new("it owns the public schema or an object in it",
                """
                EXISTS (
                    SELECT 1
                    FROM pg_catalog.pg_namespace AS namespace
                    JOIN pg_catalog.pg_roles AS role_value ON role_value.rolname = @role
                    WHERE namespace.nspname = 'public'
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
                """)
        };

        foreach (var table in CatalogShape.QualifiedTableNames)
        {
            facts.Add(new(
                "it lacks SELECT, INSERT, UPDATE, or DELETE on a catalog table",
                $"NOT (has_table_privilege(@role, '{table}', 'SELECT') AND has_table_privilege(@role, '{table}', 'INSERT') AND has_table_privilege(@role, '{table}', 'UPDATE') AND has_table_privilege(@role, '{table}', 'DELETE'))"));

            // Web and the worker share the catalog with migrate's DDL: neither may
            // truncate a table, block its writes with a referencing constraint, or
            // attach behavior to them with a trigger.
            facts.Add(new(
                "it can truncate, reference, or add a trigger to a catalog table",
                TargetPrivilegeFact.CanWrite(table, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES")));
        }

        return facts;
    }

    /// <summary>
    /// Refuses, before any change, when a relation in <c>public</c> already holds the name
    /// of an index the action would create: the six tables are absent (create) or lack
    /// these indexes (upgrade), so any holder is some other relation.
    /// </summary>
    private static async Task RefuseNameCollisionsAsync(
        ReadOnlyStatementExecutor reader,
        IEnumerable<string> indexNames,
        CancellationToken cancellationToken)
    {
        var names = indexNames.ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new TargetDatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }
    }

    private static async Task ExecuteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

internal enum CatalogShapeAction
{
    Create,
    Upgrade,
    Verify
}

/// <param name="Adopted">The run adopts the database, or its marker records origin <c>adopted</c>.</param>
internal sealed record CatalogShapePlan(CatalogShapeAction Action, bool ObanJobsExists, bool Adopted);
