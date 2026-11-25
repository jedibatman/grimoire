using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="MigrationStepOrder.AnalyticsShape"/>. In one
/// transaction on the lock connection it creates the v1 analytics shape when none of its
/// three tables exists, or verifies all three exactly; then it compares the result with the
/// manifest and stamps the <c>analytics</c> row of <c>grimoire_platform.shape_versions</c>.
/// There is no upgrade path. Every refusal the database can cause is decided by the
/// read-only <see cref="PreflightAsync"/> too, so a refused run changes nothing. It also owns
/// the web-role grants and facts for the three tables, with least privilege: the snapshot
/// header is inserted and updated, its positions are inserted and deleted, and product
/// events are only inserted.
/// </summary>
internal sealed class AnalyticsShapeStep(ILogger<AnalyticsShapeStep> logger) : IMigrationStep
{
    /// <summary>The three tables are a partial set or differ from v1 in some object class.</summary>
    public const string ShapeMismatchReason = "analytics_shape_mismatch";

    /// <summary>
    /// The migration role does not own one of the three tables, or, before a create, can
    /// neither own nor reference <c>users</c>.
    /// </summary>
    public const string OwnershipReason = "analytics_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create would add, or a
    /// standalone type holds a table's name, so the create would fail part way.
    /// </summary>
    public const string NameCollisionReason = "analytics_name_collision";

    public const string NameCollisionObjectClass = "index";

    public const string TypeCollisionObjectClass = "type";

    private const string ShapeVersionsTable = "grimoire_platform.shape_versions";

    private const string TablesSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN ('collection_value_snapshots', 'collection_value_snapshot_positions', 'product_events')
        """;

    /// <summary>
    /// Whether <c>users</c> exists but the migration role can neither own nor reference it.
    /// A <c>users</c> that does not exist yet is created by the identity step, owned by the
    /// migration role.
    /// </summary>
    private const string UsersSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname = 'users'
          AND relation.relkind IN ('r', 'p')
          AND NOT (
              pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE')
              OR pg_catalog.has_table_privilege(current_user, relation.oid, 'REFERENCES'))
        """;

    /// <summary>
    /// Standalone types in <c>public</c> holding a table's name. A composite type is a
    /// relation's row type, which the table count already sees by name.
    /// </summary>
    private const string TypeCollisionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_type AS type_value
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = type_value.typnamespace
        WHERE namespace.nspname = 'public'
          AND type_value.typtype <> 'c'
          AND type_value.typname IN ('collection_value_snapshots', 'collection_value_snapshot_positions', 'product_events')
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
        INSERT INTO {ShapeVersionsTable} (shape, manifest_version, stamped_at)
        VALUES (@shape, @version, now())
        ON CONFLICT (shape) DO UPDATE
        SET manifest_version = excluded.manifest_version,
            stamped_at = excluded.stamped_at
        """;

    /// <summary>Each table's web-role privileges, and the DML privileges it is denied.</summary>
    private static readonly (string Table, string[] Granted, string[] Denied)[] TablePrivileges =
    [
        (AnalyticsShape.Snapshots, ["SELECT", "INSERT", "UPDATE"], ["DELETE"]),
        (AnalyticsShape.SnapshotPositions, ["SELECT", "INSERT", "DELETE"], ["UPDATE"]),
        (AnalyticsShape.ProductEvents, ["SELECT", "INSERT"], ["UPDATE", "DELETE"])
    ];

    /// <summary>Privileges the web role holds on no analytics table.</summary>
    private static readonly string[] AlwaysDenied = ["TRUNCATE", "REFERENCES", "TRIGGER"];

    public int Order => MigrationStepOrder.AnalyticsShape;

    public async Task PreflightAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            await PlanAsync(new ReadOnlyStatementExecutor(run.LockConnection, null), cancellationToken);
        }
        catch (DatabaseRefusedException refusal)
        {
            LogRefusal(refusal, stopwatch.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    public async Task RunAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var action = await ApplyAsync(run, cancellationToken);
            if (action == AnalyticsShapeAction.Create)
            {
                DiagnosticEvents.AnalyticsShapeCreated(logger, AnalyticsShape.ManifestVersion, stopwatch.Elapsed.TotalMilliseconds);
            }
            else
            {
                DiagnosticEvents.AnalyticsShapeVerified(logger, AnalyticsShape.ManifestVersion, stopwatch.Elapsed.TotalMilliseconds);
            }
        }
        catch (DatabaseRefusedException refusal)
        {
            LogRefusal(refusal, stopwatch.Elapsed.TotalMilliseconds);
            throw;
        }
    }

    private void LogRefusal(DatabaseRefusedException refusal, double elapsedMs)
    {
        if (refusal.ObjectClass == OwnershipObjectClass)
        {
            DiagnosticEvents.AnalyticsShapeOwnershipRefused(logger, refusal.Reason, AnalyticsShape.ManifestVersion, elapsedMs);
        }
        else
        {
            DiagnosticEvents.AnalyticsShapeRefused(
                logger,
                refusal.Reason,
                refusal.ObjectClass,
                AnalyticsShape.ManifestVersion,
                elapsedMs);
        }
    }

    private static async Task<AnalyticsShapeAction> ApplyAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var action = await PlanAsync(reader, cancellationToken);

        if (action == AnalyticsShapeAction.Create)
        {
            await using var create = new NpgsqlCommand(AnalyticsShapeDdl.CreateSql, run.LockConnection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);

            var mismatch = await AnalyticsShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", AnalyticsShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A verify that finds the current row writes nothing.
        if (action == AnalyticsShapeAction.Create ||
            stamped.Count == 0 ||
            stamped[0] != AnalyticsShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(StampSql, run.LockConnection, transaction);
            stamp.Parameters.AddWithValue("shape", AnalyticsShape.ShapeName);
            stamp.Parameters.AddWithValue("version", AnalyticsShape.ManifestVersion);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return action;
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone. Every existing analytics table must be
    /// owned by the migration role. Then all three tables must exist and match v1 exactly, or
    /// none may exist; a create also needs ownership of, or <c>REFERENCES</c> on, an existing
    /// <c>users</c>, and no other relation or type holding a name it would add.
    /// </summary>
    internal static async Task<AnalyticsShapeAction> PlanAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        var (existing, notOwned) = await reader.QuerySingleAsync(
            TablesSql,
            static row => (row.GetInt32(0), row.GetInt32(1)),
            cancellationToken);
        if (notOwned > 0)
        {
            throw new DatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        if (existing > 0 && existing < AnalyticsShape.QualifiedTableNames.Count)
        {
            throw new DatabaseRefusedException(ShapeMismatchReason, "table");
        }

        if (existing > 0)
        {
            var mismatch = await AnalyticsShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }

            return AnalyticsShapeAction.Verify;
        }

        var unreferenceable = await reader.QuerySingleAsync(
            UsersSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (unreferenceable > 0)
        {
            throw new DatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        var typeCollisions = await reader.QuerySingleAsync(
            TypeCollisionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (typeCollisions > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
        }

        var names = AnalyticsShape.Manifest.Shape.Indexes.Select(static index => index.Name).ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }

        return AnalyticsShapeAction.Create;
    }

    /// <summary>
    /// After revoking whatever the role held on the three tables: <c>SELECT</c>,
    /// <c>INSERT</c>, and <c>UPDATE</c> on the snapshot header; <c>SELECT</c>,
    /// <c>INSERT</c>, and <c>DELETE</c> on its positions; and <c>SELECT</c> and
    /// <c>INSERT</c> on the product events. Schema <c>public</c> <c>USAGE</c> comes from the
    /// identity step, which runs first.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {string.Join(", ", AnalyticsShape.QualifiedTableNames)} FROM {quotedWebRole}",
        .. TablePrivileges.Select(entry =>
            $"GRANT {string.Join(", ", entry.Granted)} ON TABLE {entry.Table} TO {quotedWebRole}")
    ];

    /// <summary>
    /// For each table: the granted privileges are held; each denied DML privilege, and
    /// <c>TRUNCATE</c>, <c>REFERENCES</c>, and <c>TRIGGER</c>, is not held at table level or
    /// on any column; and the web role does not own it. Deleting a user still removes that
    /// user's snapshots, positions, and events, because the cascades run with the table
    /// owner's rights.
    /// </summary>
    public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [.. Facts()];

    /// <summary>The violation for a table missing one of its granted privileges.</summary>
    public static string LacksViolation(string table) =>
        $"it lacks {Describe(TablePrivileges.Single(entry => entry.Table == table).Granted)} on {table}";

    /// <summary>The violation for a table on which the web role holds <paramref name="privilege"/>.</summary>
    public static string HoldsViolation(string table, string privilege) => $"it holds {privilege} on {table}";

    /// <summary>The violation for a table the web role owns.</summary>
    public static string OwnsViolation(string table) => $"it owns {table}";

    private static IEnumerable<PrivilegeFact> Facts()
    {
        foreach (var (table, granted, denied) in TablePrivileges)
        {
            yield return new(
                LacksViolation(table),
                $"NOT ({string.Join(" AND ", granted.Select(privilege => Has(table, privilege)))})");

            foreach (var privilege in denied.Concat(AlwaysDenied))
            {
                yield return new(HoldsViolation(table, privilege), Holds(table, privilege));
            }

            yield return new(OwnsViolation(table), Owns(table));
        }
    }

    private static string Describe(string[] privileges) =>
        privileges.Length switch
        {
            1 => privileges[0],
            2 => $"{privileges[0]} or {privileges[1]}",
            _ => $"{string.Join(", ", privileges[..^1])}, or {privileges[^1]}"
        };

    /// <summary>
    /// Table level, and for <c>UPDATE</c> and <c>REFERENCES</c> also any single column, as
    /// effective privileges, so a grant through PUBLIC or an inherited role counts too.
    /// </summary>
    private static string Holds(string table, string privilege) =>
        privilege is "UPDATE" or "REFERENCES"
            ? PrivilegeFact.CanWrite(table, privilege, privilege)
            : Has(table, privilege);

    private static string Has(string table, string privilege) =>
        $"has_table_privilege(@role, '{table}', '{privilege}')";

    private static string Owns(string table) =>
        $"""
        EXISTS (
            SELECT 1
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_roles AS role_value ON role_value.oid = relation.relowner
            WHERE relation.oid = pg_catalog.to_regclass('{table}')
              AND role_value.rolname = @role)
        """;
}

internal enum AnalyticsShapeAction
{
    Create,
    Verify
}
