using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="MigrationStepOrder.RulesTextShape"/>, right after the
/// rules shape step, whose <c>mtg_rulesets</c> its foreign key needs. In one transaction on the
/// lock connection it creates the v1 rules text shape when <c>mtg_rule_texts</c> does not
/// exist, including on a database whose ruleset tables already hold rows, or verifies it
/// exactly; then it compares the result with the manifest and stamps the <c>rules_text</c> row
/// of <c>grimoire_platform.shape_versions</c>. There is no upgrade path. Every refusal the
/// database can cause is decided by the read-only <see cref="PreflightAsync"/> too, so a
/// refused run changes nothing. Its one grant list gives the web role <c>SELECT</c> and
/// <c>INSERT</c> on <c>mtg_rule_texts</c> and nothing else.
/// </summary>
internal sealed class RulesTextShapeStep(ILogger<RulesTextShapeStep> logger) : IMigrationStep
{
    /// <summary>The table differs from v1 in some object class.</summary>
    public const string ShapeMismatchReason = "rules_text_shape_mismatch";

    /// <summary>The migration role does not own <c>mtg_rule_texts</c>.</summary>
    public const string OwnershipReason = "rules_text_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create would add, or a
    /// standalone type holds the table's name, so the create would fail part way.
    /// </summary>
    public const string NameCollisionReason = "rules_text_name_collision";

    public const string NameCollisionObjectClass = "index";

    public const string TypeCollisionObjectClass = "type";

    private const string ShapeVersionsTable = "grimoire_platform.shape_versions";

    private const string TablesSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname = 'mtg_rule_texts'
        """;

    /// <summary>
    /// Standalone types in <c>public</c> holding the table's name. A composite type is a
    /// relation's row type, which the table count already sees by name.
    /// </summary>
    private const string TypeCollisionsSql = """
        SELECT count(*)::integer
        FROM pg_catalog.pg_type AS type_value
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = type_value.typnamespace
        WHERE namespace.nspname = 'public'
          AND type_value.typtype <> 'c'
          AND type_value.typname = 'mtg_rule_texts'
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

    /// <summary>Privileges the web role never holds on <c>mtg_rule_texts</c>.</summary>
    private static readonly string[] DeniedPrivileges = ["UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER"];

    /// <summary>
    /// The one grant list: the only source of the web role's privileges on
    /// <c>mtg_rule_texts</c>. No later step adds to or widens it.
    /// </summary>
    public static IReadOnlyList<(string Table, IReadOnlyList<string> Privileges)> GrantList { get; } =
    [
        (RulesTextShape.RuleTexts, ["SELECT", "INSERT"])
    ];

    public int Order => MigrationStepOrder.RulesTextShape;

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
            if (action == RulesTextShapeAction.Create)
            {
                DiagnosticEvents.PlaytestRulesTextShapeCreated(
                    logger,
                    RulesTextShape.ManifestVersionNumber,
                    stopwatch.Elapsed.TotalMilliseconds);
            }
            else
            {
                DiagnosticEvents.PlaytestRulesTextShapeVerified(
                    logger,
                    RulesTextShape.ManifestVersionNumber,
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
            DiagnosticEvents.PlaytestRulesTextShapeOwnershipRefused(
                logger,
                refusal.Reason,
                RulesTextShape.ManifestVersionNumber,
                elapsedMs);
        }
        else
        {
            DiagnosticEvents.PlaytestRulesTextShapeRefused(
                logger,
                refusal.Reason,
                refusal.ObjectClass,
                RulesTextShape.ManifestVersionNumber,
                elapsedMs);
        }
    }

    private static async Task<RulesTextShapeAction> ApplyAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var action = await PlanAsync(reader, cancellationToken);

        if (action == RulesTextShapeAction.Create)
        {
            await using var create = new NpgsqlCommand(RulesTextShapeDdl.CreateSql, run.LockConnection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);

            var mismatch = await RulesTextShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", RulesTextShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A verify that finds the current row writes nothing.
        if (action == RulesTextShapeAction.Create ||
            stamped.Count == 0 ||
            stamped[0] != RulesTextShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(StampSql, run.LockConnection, transaction);
            stamp.Parameters.AddWithValue("shape", RulesTextShape.ShapeName);
            stamp.Parameters.AddWithValue("version", RulesTextShape.ManifestVersion);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return action;
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone. When <c>mtg_rule_texts</c> exists, the
    /// migration role must own it and it must match v1 exactly, its foreign key to
    /// <c>mtg_rulesets</c> included; otherwise a create needs no other relation or type
    /// holding a name it would add. It does not look at <c>mtg_rulesets</c>: the rules shape
    /// step, which runs first, creates or verifies it, and its preflight refuses first.
    /// </summary>
    internal static async Task<RulesTextShapeAction> PlanAsync(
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

        if (existing > 0)
        {
            var mismatch = await RulesTextShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }

            return RulesTextShapeAction.Verify;
        }

        var typeCollisions = await reader.QuerySingleAsync(
            TypeCollisionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (typeCollisions > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
        }

        var names = RulesTextShape.Manifest.Shape.Indexes.Select(static index => index.Name).ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }

        return RulesTextShapeAction.Create;
    }

    /// <summary>
    /// After revoking whatever the role held on <c>mtg_rule_texts</c>, the one entry of
    /// <see cref="GrantList"/>. Schema <c>public</c> <c>USAGE</c> comes from the identity step.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {RulesTextShape.RuleTexts} FROM {quotedWebRole}",
        .. GrantList.Select(entry =>
            $"GRANT {string.Join(", ", entry.Privileges)} ON TABLE {entry.Table} TO {quotedWebRole}")
    ];

    /// <summary>
    /// The web role holds none of <c>UPDATE</c>, <c>DELETE</c>, <c>TRUNCATE</c>,
    /// <c>REFERENCES</c>, or <c>TRIGGER</c> on <c>mtg_rule_texts</c>, at table level or, for
    /// <c>UPDATE</c> and <c>REFERENCES</c>, on any column. A text row is never changed once
    /// written, and deleting a ruleset removes its text rows through the cascade, which runs
    /// with the table owner's rights.
    /// </summary>
    public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [.. Facts()];

    /// <summary>The violation for the table on which the web role holds <paramref name="privilege"/>.</summary>
    public static string HoldsViolation(string privilege) => $"it holds {privilege} on {RulesTextShape.RuleTexts}";

    private static IEnumerable<PrivilegeFact> Facts()
    {
        foreach (var privilege in DeniedPrivileges)
        {
            yield return new(HoldsViolation(privilege), Holds(RulesTextShape.RuleTexts, privilege));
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

internal enum RulesTextShapeAction
{
    Create,
    Verify
}
