using System.Diagnostics;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.Features.Decks.Internal.Persistence;

/// <summary>
/// The <c>migrate</c> step at <see cref="MigrationStepOrder.DeckShape"/>. In one transaction
/// on the lock connection it creates the v1 deck shape when none of its five tables exists,
/// or verifies all five exactly; then it compares the result with the manifest and stamps
/// the <c>decks</c> row of <c>grimoire_platform.shape_versions</c>. Every refusal the
/// database can cause is decided by the read-only <see cref="PreflightAsync"/> too, so a
/// refused run changes nothing. It also owns the web-role grants and facts for the five
/// tables: full DML on the deck tables and <c>SELECT</c> only on the banlist tables.
/// </summary>
internal sealed class DeckShapeStep(ILogger<DeckShapeStep> logger) : IMigrationStep
{
    /// <summary>The five tables are a partial set or differ from v1 in some object class.</summary>
    public const string ShapeMismatchReason = "deck_shape_mismatch";

    /// <summary>
    /// The migration role does not own one of the five tables, or can neither own nor
    /// reference <c>users</c>, <c>catalog_oracle_cards</c>, or <c>catalog_prints</c>.
    /// </summary>
    public const string OwnershipReason = "deck_ownership";

    public const string OwnershipObjectClass = "ownership";

    /// <summary>
    /// Another relation already has the name of an index the create would add, or a
    /// standalone type holds a table's name, so the create would fail part way.
    /// </summary>
    public const string NameCollisionReason = "deck_name_collision";

    public const string NameCollisionObjectClass = "index";

    public const string TypeCollisionObjectClass = "type";

    public const string RulesetsTable = "public.mtg_rulesets";

    public const string RuleEntriesTable = "public.mtg_rule_entries";

    public const string LacksDeckDmlViolation = "it lacks SELECT, INSERT, UPDATE, or DELETE on a deck table";
    public const string LacksBanlistSelectViolation = "it lacks SELECT on a banlist table";
    public const string BanlistUpdateOrDeleteViolation = "it can update or delete a banlist table";
    public const string BanlistInsertViolation = "it can insert into a banlist table";
    public const string DeckTableExtraViolation = "it can truncate, reference, or add a trigger to a deck table";
    public const string BanlistTableExtraViolation = "it can truncate, reference, or add a trigger to a banlist table";
    public const string OwnsDeckTableViolation = "it owns a deck table";
    public const string OwnsBanlistTableViolation = "it owns a banlist table";
    public const string LacksRulesetGrantViolation = "it lacks the rules step's SELECT or INSERT on a ruleset table";
    public const string LacksBanlistInsertViolation = "it lacks the rules step's INSERT on a banlist table";
    public const string RulesetTableExtraViolation =
        "it can update, delete, truncate, reference, or add a trigger to a ruleset table";

    private const string ShapeVersionsTable = "grimoire_platform.shape_versions";

    private const string TablesSql = """
        SELECT count(*)::integer,
               count(*) FILTER (WHERE NOT pg_catalog.pg_has_role(current_user, relation.relowner, 'USAGE'))::integer
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relname IN (
              'decks', 'deck_entries', 'deck_commanders', 'mtg_banlist_snapshots', 'mtg_banlist_entries')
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
          AND relation.relname IN ('users', 'catalog_oracle_cards', 'catalog_prints')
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
          AND type_value.typname IN (
              'decks', 'deck_entries', 'deck_commanders', 'mtg_banlist_snapshots', 'mtg_banlist_entries')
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

    public int Order => MigrationStepOrder.DeckShape;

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
            if (action == DeckShapeAction.Create)
            {
                DiagnosticEvents.DeckShapeCreated(logger, DeckShape.ManifestVersion, stopwatch.Elapsed.TotalMilliseconds);
            }
            else
            {
                DiagnosticEvents.DeckShapeVerified(logger, DeckShape.ManifestVersion, stopwatch.Elapsed.TotalMilliseconds);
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
            DiagnosticEvents.DeckShapeOwnershipRefused(logger, refusal.Reason, DeckShape.ManifestVersion, elapsedMs);
        }
        else
        {
            DiagnosticEvents.DeckShapeRefused(
                logger,
                refusal.Reason,
                refusal.ObjectClass,
                DeckShape.ManifestVersion,
                elapsedMs);
        }
    }

    private static async Task<DeckShapeAction> ApplyAsync(MigrationRun run, CancellationToken cancellationToken)
    {
        await using var transaction = await run.LockConnection.BeginTransactionAsync(cancellationToken);
        var reader = new ReadOnlyStatementExecutor(run.LockConnection, transaction);
        var action = await PlanAsync(reader, cancellationToken);

        if (action == DeckShapeAction.Create)
        {
            await using var create = new NpgsqlCommand(DeckShapeDdl.CreateSql, run.LockConnection, transaction);
            await create.ExecuteNonQueryAsync(cancellationToken);

            var mismatch = await DeckShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }
        }

        var stamped = await reader.QueryAsync(
            ShapeVersionSql,
            parameters => parameters.AddWithValue("shape", DeckShape.ShapeName),
            static row => row.IsDBNull(0) ? null : row.GetString(0),
            cancellationToken);

        // A verify that finds the current row writes nothing.
        if (action == DeckShapeAction.Create ||
            stamped.Count == 0 ||
            stamped[0] != DeckShape.ManifestVersion)
        {
            await using var stamp = new NpgsqlCommand(StampSql, run.LockConnection, transaction);
            stamp.Parameters.AddWithValue("shape", DeckShape.ShapeName);
            stamp.Parameters.AddWithValue("version", DeckShape.ManifestVersion);
            await stamp.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return action;
    }

    /// <summary>
    /// Decides the action from <c>pg_catalog</c> alone. Every existing deck table must be
    /// owned by the migration role, and each existing referenced table owned or referenceable
    /// by it. Then all five tables must exist and match v1 exactly, or none may exist; a
    /// create also needs no other relation or type holding a name it would add.
    /// </summary>
    internal static async Task<DeckShapeAction> PlanAsync(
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

        var unreferenceable = await reader.QuerySingleAsync(
            ReferencedTablesSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (unreferenceable > 0)
        {
            throw new DatabaseRefusedException(OwnershipReason, OwnershipObjectClass);
        }

        if (existing > 0 && existing < DeckShape.QualifiedTableNames.Count)
        {
            throw new DatabaseRefusedException(ShapeMismatchReason, "table");
        }

        if (existing > 0)
        {
            var mismatch = await DeckShape.MismatchAsync(reader, cancellationToken);
            if (mismatch is not null)
            {
                throw new DatabaseRefusedException(ShapeMismatchReason, mismatch);
            }

            return DeckShapeAction.Verify;
        }

        var typeCollisions = await reader.QuerySingleAsync(
            TypeCollisionsSql,
            static row => row.GetInt32(0),
            cancellationToken);
        if (typeCollisions > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, TypeCollisionObjectClass);
        }

        var names = DeckShape.Manifest.Shape.Indexes.Select(static index => index.Name).ToArray();
        var collisions = await reader.QueryAsync(
            NameCollisionsSql,
            parameters => parameters.AddWithValue("names", NpgsqlDbType.Array | NpgsqlDbType.Text, names),
            static row => row.GetInt32(0),
            cancellationToken);
        if (collisions.Single() > 0)
        {
            throw new DatabaseRefusedException(NameCollisionReason, NameCollisionObjectClass);
        }

        return DeckShapeAction.Create;
    }

    /// <summary>
    /// After revoking whatever the role held on the five tables: <c>SELECT</c>,
    /// <c>INSERT</c>, <c>UPDATE</c>, and <c>DELETE</c> on the deck tables, and <c>SELECT</c>
    /// only on the banlist tables, because nothing here writes them. The rules shape step,
    /// which runs later, grants the banlist <c>INSERT</c> in its own list. Schema
    /// <c>public</c> <c>USAGE</c> comes from the identity step, which runs first.
    /// </summary>
    public IReadOnlyList<string> GrantStatements(string quotedWebRole) =>
    [
        $"REVOKE ALL ON TABLE {string.Join(", ", DeckShape.QualifiedTableNames)} FROM {quotedWebRole}",
        $"GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE {string.Join(", ", DeckShape.DeckTables)} TO {quotedWebRole}",
        $"GRANT SELECT ON TABLE {string.Join(", ", DeckShape.BanlistTables)} TO {quotedWebRole}"
    ];

    /// <summary>The facts while no rules shape step is registered.</summary>
    public IReadOnlyList<PrivilegeFact> PrivilegeFacts { get; } = [.. CommonFacts(), .. NoRulesStepFacts()];

    /// <summary>
    /// The facts for the registered steps. Without a step at
    /// <see cref="MigrationStepOrder.RulesShape"/> the web role may not insert into either
    /// banlist table, and no ruleset table is named: those tables do not exist yet, and the
    /// platform fact that forbids every unowned <c>public</c> table covers them once they do.
    /// With that step registered, the role must hold exactly its four-entry grant list on
    /// top of the deck grants, and nothing more on the ruleset tables.
    /// </summary>
    public IReadOnlyList<PrivilegeFact> PrivilegeFactsFor(IReadOnlySet<int> registeredOrders)
    {
        ArgumentNullException.ThrowIfNull(registeredOrders);

        return registeredOrders.Contains(MigrationStepOrder.RulesShape)
            ? [.. CommonFacts(), .. RulesStepFacts()]
            : PrivilegeFacts;
    }

    private static IEnumerable<PrivilegeFact> CommonFacts()
    {
        foreach (var table in DeckShape.DeckTables)
        {
            yield return new(
                LacksDeckDmlViolation,
                $"NOT ({Has(table, "SELECT")} AND {Has(table, "INSERT")} AND {Has(table, "UPDATE")} AND {Has(table, "DELETE")})");
        }

        foreach (var table in DeckShape.BanlistTables)
        {
            yield return new(LacksBanlistSelectViolation, $"NOT {Has(table, "SELECT")}");

            // A banlist row is never changed once written, by any role or feature.
            yield return new(BanlistUpdateOrDeleteViolation, PrivilegeFact.CanWrite(table, "UPDATE,DELETE", "UPDATE"));
        }

        // Referential actions from users and the catalog run with the owner's rights, so the
        // web role needs nothing beyond DML: it may not truncate a table, block its writes
        // with a referencing constraint, attach a trigger, or own it.
        foreach (var table in DeckShape.DeckTables)
        {
            yield return new(DeckTableExtraViolation, PrivilegeFact.CanWrite(table, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES"));
            yield return new(OwnsDeckTableViolation, Owns(table));
        }

        foreach (var table in DeckShape.BanlistTables)
        {
            yield return new(BanlistTableExtraViolation, PrivilegeFact.CanWrite(table, "TRUNCATE,REFERENCES,TRIGGER", "REFERENCES"));
            yield return new(OwnsBanlistTableViolation, Owns(table));
        }
    }

    private static IEnumerable<PrivilegeFact> NoRulesStepFacts()
    {
        foreach (var table in DeckShape.BanlistTables)
        {
            yield return new(BanlistInsertViolation, PrivilegeFact.CanWrite(table, "INSERT", "INSERT"));
        }
    }

    private static IEnumerable<PrivilegeFact> RulesStepFacts()
    {
        foreach (var table in new[] { RulesetsTable, RuleEntriesTable })
        {
            yield return new(LacksRulesetGrantViolation, $"NOT ({Has(table, "SELECT")} AND {Has(table, "INSERT")})");
            yield return new(
                RulesetTableExtraViolation,
                PrivilegeFact.CanWrite(table, "UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER", "UPDATE,REFERENCES"));
        }

        foreach (var table in DeckShape.BanlistTables)
        {
            yield return new(LacksBanlistInsertViolation, $"NOT {Has(table, "INSERT")}");
        }
    }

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

internal enum DeckShapeAction
{
    Create,
    Verify
}
