using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="MigrationStepOrder.RulesShape"/>. In one transaction
/// on the lock connection it creates the v1 rules shape when neither ruleset table exists, or
/// verifies both exactly; then it compares the result with the manifest and stamps the
/// <c>rules</c> row of <c>grimoire_platform.shape_versions</c>. There is no upgrade path. Every
/// refusal the database can cause is decided by the read-only <see cref="PreflightAsync"/> too,
/// so a refused run changes nothing. It also owns one grant list for the web role:
/// <c>SELECT</c> and <c>INSERT</c> on both ruleset tables, and <c>INSERT</c> on both banlist
/// tables, which the deck shape creates and grants <c>SELECT</c> on.
/// </summary>
internal sealed class RulesShapeStep(ILogger<RulesShapeStep> logger) : IMigrationStep
{
    /// <summary>The two tables are a partial set or differ from v1 in some object class.</summary>
    public const string ShapeMismatchReason = "rules_shape_mismatch";

    /// <summary>The migration role does not own one of the ruleset tables.</summary>
    public const string OwnershipReason = "rules_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create would add, or a
    /// standalone type holds a table's name, so the create would fail part way.
    /// </summary>
    public const string NameCollisionReason = "rules_name_collision";

    public const string NameCollisionObjectClass = "index";

    public const string TypeCollisionObjectClass = "type";

    private const string ShapeVersionsTable = "grimoire_platform.shape_versions";

    private const string TablesSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN ('mtg_rulesets', 'mtg_rule_entries')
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
          AND type_value.typname IN ('mtg_rulesets', 'mtg_rule_entries')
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

    /// <summary>Privileges the web role holds on none of the four tables.</summary>
    private static readonly string[] DeniedPrivileges = ["UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];

    /// <summary>
    /// The one grant list: each table and the privileges this step grants the web role on it.
    /// No later step adds to or widens it.
    /// </summary>
    public static IReadOnlyList<(string Table, IReadOnlyList<string> Privileges)> GrantList { get; } =
    [
        (RulesShape.Rulesets, ["SELECT", "INSERT"]),
        (RulesShape.RuleEntries, ["SELECT", "INSERT"]),
        (RulesShape.BanlistSnapshots, ["INSERT"]),
        (RulesShape.BanlistEntries, ["INSERT"])
    ];

    /// <summary>The four tables the facts cover: both ruleset tables, then both banlist tables.</summary>
    public static IReadOnlyList<string> FactTables { get; } = [.. GrantList.Select(static entry => entry.Table)];

    public int Order => MigrationStepOrder.RulesShape;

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
            if (action == RulesShapeAction.Create)
            {
                DiagnosticEvents.PlaytestRulesShapeCreated(
                    logger,
                    RulesShape.ManifestVersionNumber,
                    stopwatch.Elapsed.TotalMilliseconds);
            }
            else
            {
                DiagnosticEvents.PlaytestRulesShapeVerified(
                    logger,
                    RulesShape.ManifestVersionNumber,
                    stopwatch.Elapsed.TotalMilliseconds);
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
            DiagnosticEvents.PlaytestRulesShapeOwnershipRefused(
                logger,
                refusal.Reason,
                RulesShape.ManifestVersionNumber,
                elapsedMs);
        }
        else
        {
            DiagnosticEvents.PlaytestRulesShapeRefused(
                logger,
                refusal.Reason,
                refusal.ObjectClass,
                RulesShape.ManifestVersionNumber,
                elapsedMs);
        }
    }

    private static async Task<RulesShapeAction> ApplyAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var action = await PlanAsync(reader, cancellationToken);

        if (action == RulesShapeAction.Create)
        {
            await using var create = new NpgsqlCommand(RulesShapeDdl.CreateSql, run.LockConnection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);

            var mismatch = await RulesShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", RulesShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A verify that finds the current row writes nothing.
        if (action == RulesShapeAction.Create ||
            stamped.Count == 0 ||
            stamped[0] != RulesShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(StampSql, run.LockConnection, transaction);
            stamp.Parameters.AddWithValue("shape", RulesShape.ShapeName);
            stamp.Parameters.AddWithValue("version", RulesShape.ManifestVersion);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return action;
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone. When either ruleset table exists, the
    /// migration role must own every one that exists. Then both tables must exist and match
    /// v1 exactly, or neither may exist; a create also needs no other relation or type holding
    /// a name it would add. The ruleset tables reference nothing outside themselves, so no
    /// other table is checked.
    /// </summary>
    internal static async Task<RulesShapeAction> PlanAsync(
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

        if (existing > 0 && existing < RulesShape.QualifiedTableNames.Count)
        {
            throw new DatabaseRefusedException(ShapeMismatchReason, "table");
        }

        if (existing > 0)
        {
            var mismatch = await RulesShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }

            return RulesShapeAction.Verify;
        }

        var typeCollisions = await reader.QuerySingleAsync(
            TypeCollisionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (typeCollisions > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
        }

        var names = RulesShape.Manifest.Shape.Indexes.Select(static index => index.Name).ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }

        return RulesShapeAction.Create;
    }

    /// <summary>
    /// After revoking whatever the role held on the two ruleset tables, the four entries of
    /// <see cref="GrantList"/>. The banlist tables are not revoked here: the deck step, which
    /// runs earlier, revokes and grants <c>SELECT</c> on them, and this list adds
    /// <c>INSERT</c>. Schema <c>public</c> <c>USAGE</c> comes from the identity step.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {string.Join(", ", RulesShape.QualifiedTableNames)} FROM {quotedWebRole}",
        .. GrantList.Select(entry =>
            $"GRANT {string.Join(", ", entry.Privileges)} ON TABLE {entry.Table} TO {quotedWebRole}")
    ];

    /// <summary>
    /// For each of the four tables, the web role holds none of <c>UPDATE</c>, <c>DELETE</c>,
    /// <c>TRUNCATE</c>, <c>REFERENCES</c>, or <c>TRIGGER</c>, at table level or, for
    /// <c>UPDATE</c> and <c>REFERENCES</c>, on any column. A ruleset or banlist row is never
    /// changed once written, and deleting a ruleset removes its entries through the cascade,
    /// which runs with the table owner's rights. The deck step's facts require the granted
    /// privileges once this step is registered.
    /// </summary>
    public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [.. Facts()];

    /// <summary>The violation for a table on which the web role holds <paramref name="privilege"/>.</summary>
    public static string HoldsViolation(string table, string privilege) => $"it holds {privilege} on {table}";

    private static IEnumerable<PrivilegeFact> Facts()
    {
        foreach (var table in FactTables)
        {
            foreach (var privilege in DeniedPrivileges)
            {
                yield return new(HoldsViolation(table, privilege), Holds(table, privilege));
            }
        }
    }

    /// <summary>
    /// Table level, and for <c>UPDATE</c> and <c>REFERENCES</c> also any single column, as
    /// effective privileges, so a grant through PUBLIC or an inherited role counts too.
    /// </summary>
    private static string Holds(string table, string privilege) =>
        privilege is "UPDATE" or "REFERENCES"
            ? PrivilegeFact.CanWrite(table, privilege, privilege)
            : $"has_table_privilege(@role, '{table}', '{privilege}')";
}

internal enum RulesShapeAction
{
    Create,
    Verify
}
