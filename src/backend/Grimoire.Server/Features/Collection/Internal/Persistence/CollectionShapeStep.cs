using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="TargetMigrationStepOrder.CollectionShape"/>
/// (design Decision 2). In one transaction on the lock connection it creates the v1
/// collection shape when <c>public.cards</c> is absent, or verifies an existing one exactly;
/// then it compares the result with the manifest and stamps the <c>collection</c> row of
/// <c>grimoire_platform.target_shape_versions</c>. Every refusal the database can cause is
/// decided by the read-only <see cref="PreflightAsync"/> too, so an adoption run refuses
/// before the identity step stamps the marker. It also owns the web-role grants and facts
/// for <c>cards</c>.
/// </summary>
internal sealed class CollectionShapeStep(ILogger<CollectionShapeStep> logger) : ITargetMigrationStep
{
    /// <summary><c>cards</c> differs from v1 in some object class.</summary>
    public const string ShapeMismatchReason = "target_collection_shape_mismatch";

    /// <summary>
    /// The migration role does not own <c>cards</c>, or, before a create, can neither own
    /// nor reference <c>users</c> or <c>catalog_prints</c>.
    /// </summary>
    public const string OwnershipReason = "target_collection_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create would add, or a
    /// standalone type is named <c>cards</c>, so the create would fail part way.
    /// </summary>
    public const string NameCollisionReason = "target_collection_name_collision";

    public const string NameCollisionObjectClass = "index";

    public const string TypeCollisionObjectClass = "type";

    /// <summary>The step created <c>cards</c>.</summary>
    public const string OriginCreated = "created";

    /// <summary>The step verified a <c>cards</c> it did not create.</summary>
    public const string OriginAdopted = "adopted";

    private const string ShapeVersionsTable = "grimoire_platform.target_shape_versions";

    private const string TableSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname = 'cards'
        """;

    /// <summary>
    /// The referenced tables that exist but that the migration role can neither own nor
    /// reference. One that does not exist yet is created by an earlier step, owned by the
    /// migration role.
    /// </summary>
    private const string ReferencedTablesSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN ('users', 'catalog_prints')
          AND relation.relkind IN ('r', 'p')
          AND NOT (
              pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE')
              OR pg_catalog.has_table_privilege(current_user, relation.oid, 'REFERENCES'))
        """;

    /// <summary>
    /// Standalone types in <c>public</c> named <c>cards</c>. A composite type is a
    /// relation's row type, which the table count already sees by name.
    /// </summary>
    private const string TypeCollisionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_type AS type_value
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = type_value.typnamespace
        WHERE namespace.nspname = 'public'
          AND type_value.typtype <> 'c'
          AND type_value.typname = 'cards'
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

    public int Order => TargetMigrationStepOrder.CollectionShape;

    public async Task PreflightAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            await PlanAsync(new ReadOnlyStatementExecutor(run.LockConnection, null), cancellationToken);
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            LogRefusal(refusal);
            throw;
        }
    }

    public async Task RunAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        try
        {
            var action = await ApplyAsync(run, cancellationToken);
            if (action == CollectionShapeAction.Create)
            {
                TargetDiagnosticEvents.CollectionShapeCreated(logger, CollectionShape.ManifestVersion);
            }
            else
            {
                TargetDiagnosticEvents.CollectionShapeVerified(logger, CollectionShape.ManifestVersion);
            }
        }
        catch (TargetDatabaseRefusedException refusal)
        {
            LogRefusal(refusal);
            throw;
        }
    }

    private void LogRefusal(TargetDatabaseRefusedException refusal)
    {
        if (refusal.ObjectClass == OwnershipObjectClass)
        {
            TargetDiagnosticEvents.CollectionShapeOwnershipRefused(logger, refusal.Reason, CollectionShape.ManifestVersion);
        }
        else
        {
            TargetDiagnosticEvents.CollectionShapeRefused(
                logger,
                refusal.Reason,
                refusal.ObjectClass,
                CollectionShape.ManifestVersion);
        }
    }

    private static async Task<CollectionShapeAction> ApplyAsync(TargetMigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var action = await PlanAsync(reader, cancellationToken);

        if (action == CollectionShapeAction.Create)
        {
            await using var create = new NpgsqlCommand(CollectionShapeDdl.CreateSql, run.LockConnection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);

            var mismatch = await CollectionShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new TargetDatabaseRefusedException(ShapeMismatchReason, mismatch);
            }
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", CollectionShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A create records origin created. A verify that finds the current row writes
        // nothing; otherwise it records origin adopted, since the step did not create the
        // table it verified.
        if (action == CollectionShapeAction.Create ||
            stamped.Count == 0 ||
            stamped[0] != CollectionShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(StampSql, run.LockConnection, transaction);
            stamp.Parameters.AddWithValue("shape", CollectionShape.ShapeName);
            stamp.Parameters.AddWithValue("version", CollectionShape.ManifestVersion);
            stamp.Parameters.AddWithValue(
                "origin",
                action == CollectionShapeAction.Create ? OriginCreated : OriginAdopted);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return action;
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone. An existing <c>cards</c> must be
    /// owned by the migration role and match v1 exactly; a create needs ownership of, or
    /// <c>REFERENCES</c> on, each existing referenced table, and no other relation or type
    /// holding a name the create would add.
    /// </summary>
    internal static async Task<CollectionShapeAction> PlanAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        var (existing, notOwned) = await reader.QuerySingleAsync(
            TableSql,
            static row => (row.GetInt32(0), row.GetInt32(1)),
            cancellationToken);
        if (notOwned > 0)
        {
            throw new TargetDatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        if (existing > 0)
        {
            var mismatch = await CollectionShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new TargetDatabaseRefusedException(ShapeMismatchReason, mismatch);
            }

            return CollectionShapeAction.Verify;
        }

        var unreferenceable = await reader.QuerySingleAsync(
            ReferencedTablesSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (unreferenceable > 0)
        {
            throw new TargetDatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        var typeCollisions = await reader.QuerySingleAsync(
            TypeCollisionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (typeCollisions > 0)
        {
            throw new TargetDatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
        }

        var names = CollectionShapeDdl.IndexNames.ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new TargetDatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }

        return CollectionShapeAction.Create;
    }

    /// <summary>
    /// <c>SELECT</c>, <c>INSERT</c>, <c>UPDATE</c>, and <c>DELETE</c> on <c>cards</c> after
    /// revoking whatever the role held on it. Schema <c>public</c> <c>USAGE</c> comes from the
    /// identity step, which runs first.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {CollectionShape.QualifiedTableName} FROM {quotedWebRole}",
        $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {CollectionShape.QualifiedTableName} TO {quotedWebRole}"
    ];

    public IReadOnlyList<TargetPrivilegeFact> PrivilegeFacts { get; } =
    [
        new(
            "it lacks SELECT, INSERT, UPDATE, or DELETE on the collection table",
            $"NOT (has_table_privilege(@role, '{CollectionShape.QualifiedTableName}', 'SELECT') AND has_table_privilege(@role, '{CollectionShape.QualifiedTableName}', 'INSERT') AND has_table_privilege(@role, '{CollectionShape.QualifiedTableName}', 'UPDATE') AND has_table_privilege(@role, '{CollectionShape.QualifiedTableName}', 'DELETE'))"),

        // Referential actions from users and catalog_prints run with the owner's rights, so
        // the web role needs nothing beyond DML: it may not truncate the table, block its
        // writes with a referencing constraint, attach a trigger, or own it.
        new(
            "it can truncate, reference, or add a trigger to the collection table",
            TargetPrivilegeFact.CanWrite(CollectionShape.QualifiedTableName, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES")),
        new(
            "it owns the collection table",
            $"""
            EXISTS (
                SELECT 1
                FROM pg_catalog.pg_class AS relation
                JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = relation.relowner
                WHERE relation.oid = pg_catalog.to_regclass('{CollectionShape.QualifiedTableName}')
                  AND role_value.rolname = @role)
            """)
    ];
}

internal enum CollectionShapeAction
{
    Create,
    Verify
}
