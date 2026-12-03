using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.Infrastructure.Persistence.Schema;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The <c>migrate</c> rules text shape step through the production <c>migrate</c>, against a
/// real PostgreSQL 16 server: create on a clean database and on an existing rules database with
/// rows, exact verify without DDL, every refusal by object class and by ownership, name and type
/// collisions, the step order and registration, the shape events <c>2174</c>–<c>2177</c>, and
/// the web role's privileges on <c>mtg_rule_texts</c>. Every rule text row is synthetic.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class RulesTextShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string ReadAndInsert =
        "SELECT=True,INSERT=True,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create and verify.

    /// <summary>
    /// A clean database gets the v1 table owned by the migration role, the <c>rules_text</c>
    /// row, and one <c>2174</c> event after the rules shape's <c>2170</c>.
    /// </summary>
    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeAndIsStamped()
    {
        await fixture.ResetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal("v1", RulesTextShape.ManifestVersion);
        Assert.Equal("v1", await ShapeVersionAsync());
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            RulesTextShape.Manifest.Lines.Order(StringComparer.Ordinal),
            (await ProjectAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(
            PostgreSqlFixture.MigratorRole,
            await fixture.ScalarAdminAsync<string>(
                "SELECT pg_catalog.pg_get_userbyid(relowner)::text FROM pg_catalog.pg_class WHERE oid = 'public.mtg_rule_texts'::regclass",
                Cancellation));

        var created = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2174);
        Assert.Equal(
            ("PlaytestRulesTextShapeCreated", "lifecycle", "migrate", "created", (object?)1),
            (created.EventId.Name, created.Properties["traceId"] as string, created.Properties["route"] as string,
                created.Properties["outcome"] as string, created.Properties["manifestVersion"]));
        Assert.IsType<double>(created.Properties["elapsedMs"]);
        Assert.True(
            logs.Entries.ToList().FindIndex(static entry => entry.EventId.Id == 2170) <
            logs.Entries.ToList().FindIndex(static entry => entry.EventId.Id == 2174));
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2175 or 2176 or 2177);
        AssertNoCredentials(fixture, created);
    }

    /// <summary>
    /// The manifest declares exactly the one table, its six columns, the array check, the
    /// cascading foreign key to <c>mtg_rulesets</c>, and the unique number index, and does not
    /// change the rules shape manifest.
    /// </summary>
    [Fact]
    public void TheManifestDeclaresTheColumnsCheckCascadeAndIndexes()
    {
        var shape = RulesTextShape.Manifest.Shape;
        Assert.Equal(["public.mtg_rule_texts"], shape.QualifiedTableNames);
        Assert.Empty(shape.Extensions);
        Assert.Empty(shape.Triggers);
        Assert.Empty(shape.Rules);
        Assert.Empty(shape.Policies);

        Assert.Equal(
            [
                "mtg_rule_texts_examples_must_be_array:c:CHECK (jsonb_typeof(examples) = 'array'::text)",
                "mtg_rule_texts_pkey:p:PRIMARY KEY (id)",
                "mtg_rule_texts_ruleset_id_fkey:f:ruleset_id->mtg_rulesets.id:c"
            ],
            shape.Constraints
                .Select(static constraint => constraint.Type == "f"
                    ? $"{constraint.Name}:f:{string.Join(",", constraint.Columns)}->{constraint.ReferencedTable}.{string.Join(",", constraint.ReferencedColumns)}:{constraint.OnDelete}"
                    : $"{constraint.Name}:{constraint.Type}:{constraint.Definition}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            ["mtg_rule_texts_pkey:unique(id)", "mtg_rule_texts_ruleset_id_number_index:unique(ruleset_id,number)"],
            shape.Indexes
                .Select(static index => $"{index.Name}:{(index.Unique ? "unique" : "")}({string.Join(",", index.Keys)})")
                .Order(StringComparer.Ordinal));

        Assert.Equal(
            [
                "body:text:-1:True", "examples:jsonb:-1:True", "id:uuid:-1:True", "inserted_at:timestamp:0:True",
                "number:varchar:259:True", "ruleset_id:uuid:-1:True"
            ],
            shape.Columns
                .Select(static column => $"{column.Name}:{column.TypeName}:{column.TypeModifier}:{column.NotNull}")
                .Order(StringComparer.Ordinal));
        Assert.All(shape.Columns, static column => Assert.Null(column.Default));
        Assert.DoesNotContain(
            RulesShape.Manifest.Shape.QualifiedTableNames,
            static table => table == RulesTextShape.RuleTexts);
    }

    /// <summary>
    /// A database whose ruleset tables match v1 and hold rows, but which has no rule text table
    /// or <c>rules_text</c> row (one migrated before this shape existed), gets the table: the
    /// rules step verifies without DDL, the text step creates, and every ruleset and entry row
    /// is kept.
    /// </summary>
    [Fact]
    public async Task AnExistingRulesDatabaseWithRowsGetsTheTable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_rule_texts;", Cancellation);
        await SetShapeRowAsync(fixture, RulesTextShape.ShapeName, null, Cancellation);
        var rules = await RulesRowDigestAsync(fixture, Cancellation);
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2171);
        Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2174);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2170 or 2172 or 2173 or 2175 or 2176 or 2177);
        Assert.Equal(rules, await RulesRowDigestAsync(fixture, Cancellation));
        Assert.Equal("v1", await ShapeVersionAsync());
        Assert.Null(await MismatchAsync());
        Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, RulesTextShape.RuleTexts, Cancellation));
        AssertNoRowData(logs);
    }

    /// <summary>
    /// A second run on a database whose rule text table holds rows verifies it without DDL,
    /// keeps every row and the <c>rules_text</c> stamp, and logs <c>2175</c> with no row data.
    /// </summary>
    [Fact]
    public async Task ASecondRunVerifiesTheShapeAndKeepsEveryRow()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await InsertRuleTextRowsAsync(fixture, Cancellation);
        var rows = await RuleTextRowDigestAsync(fixture, Cancellation);
        var stamp = await StampAsync();
        var shape = await ProjectAsync();
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal(rows, await RuleTextRowDigestAsync(fixture, Cancellation));
        Assert.Equal(stamp, await StampAsync());
        Assert.Equal(shape.Order(StringComparer.Ordinal), (await ProjectAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(2L, await fixture.ScalarAdminAsync<long>("SELECT count(*) FROM public.mtg_rule_texts", Cancellation));
        var verified = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2175);
        Assert.Equal(
            ("PlaytestRulesTextShapeVerified", "lifecycle", "migrate", "verified", (object?)1),
            (verified.EventId.Name, verified.Properties["traceId"] as string, verified.Properties["route"] as string,
                verified.Properties["outcome"] as string, verified.Properties["manifestVersion"]));
        Assert.IsType<double>(verified.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2174 or 2176 or 2177);
        AssertNoCredentials(fixture, verified);
        AssertNoRowData(logs);
    }

    /// <summary>A missing or different <c>rules_text</c> row on a verified table is stamped v1 again.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("v0")]
    [InlineData("v2")]
    public async Task AMissingOrDifferentRowOnAVerifiedTableIsRestamped(string? version)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await SetShapeRowAsync(fixture, RulesTextShape.ShapeName, version, Cancellation);

        await MigrateAsync(fixture, Cancellation);

        Assert.Equal("v1", await ShapeVersionAsync());
    }

    /// <summary>
    /// The check, the unique number index, and the foreign key hold, and deleting a ruleset
    /// removes its text rows through the cascade.
    /// </summary>
    [Theory]
    [InlineData("UPDATE public.mtg_rule_texts SET examples = '{}'::jsonb WHERE number = '100'", "23514")]
    [InlineData("UPDATE public.mtg_rule_texts SET examples = '\"text\"'::jsonb WHERE number = '100'", "23514")]
    [InlineData("UPDATE public.mtg_rule_texts SET number = '100' WHERE number = '100.1'", "23505")]
    [InlineData("UPDATE public.mtg_rule_texts SET ruleset_id = gen_random_uuid() WHERE number = '100'", "23503")]
    [InlineData("UPDATE public.mtg_rule_texts SET body = NULL WHERE number = '100'", "23502")]
    public async Task TheCheckUniqueIndexAndForeignKeyHold(string sql, string sqlState)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await InsertRuleTextRowsAsync(fixture, Cancellation);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => fixture.ExecuteMigratorAsync(sql, Cancellation));

        Assert.Equal(sqlState, refused.SqlState);
    }

    [Fact]
    public async Task DeletingARulesetCascadesToItsTextRows()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await InsertRuleTextRowsAsync(fixture, Cancellation);

        await fixture.ExecuteMigratorAsync($"DELETE FROM public.mtg_rulesets WHERE id = '{OlderRuleset}';", Cancellation);
        Assert.Equal(2L, await fixture.ScalarAdminAsync<long>("SELECT count(*) FROM public.mtg_rule_texts", Cancellation));

        await fixture.ExecuteMigratorAsync($"DELETE FROM public.mtg_rulesets WHERE id = '{LatestRuleset}';", Cancellation);
        Assert.Equal(0L, await fixture.ScalarAdminAsync<long>("SELECT count(*) FROM public.mtg_rule_texts", Cancellation));
    }

    // Refusals.

    public static TheoryData<string, string> Mismatches() => new()
    {
        { "DROP INDEX public.mtg_rule_texts_ruleset_id_number_index;", "index" },
        {
            """
            DROP INDEX public.mtg_rule_texts_ruleset_id_number_index;
            CREATE INDEX mtg_rule_texts_ruleset_id_number_index ON public.mtg_rule_texts (ruleset_id, number);
            """,
            "index"
        },
        { "CREATE INDEX mtg_rule_texts_extra_index ON public.mtg_rule_texts (number);", "index" },
        { "ALTER TABLE public.mtg_rule_texts DROP CONSTRAINT mtg_rule_texts_ruleset_id_fkey;", "constraint" },
        {
            """
            ALTER TABLE public.mtg_rule_texts DROP CONSTRAINT mtg_rule_texts_ruleset_id_fkey;
            ALTER TABLE public.mtg_rule_texts ADD CONSTRAINT mtg_rule_texts_ruleset_id_fkey
                FOREIGN KEY (ruleset_id) REFERENCES public.mtg_rulesets(id) ON DELETE RESTRICT;
            """,
            "constraint"
        },
        { "ALTER TABLE public.mtg_rule_texts DROP CONSTRAINT mtg_rule_texts_examples_must_be_array;", "constraint" },
        {
            """
            ALTER TABLE public.mtg_rule_texts DROP CONSTRAINT mtg_rule_texts_examples_must_be_array;
            ALTER TABLE public.mtg_rule_texts ADD CONSTRAINT mtg_rule_texts_examples_must_be_array
                CHECK (jsonb_typeof(examples) IN ('array', 'object'));
            """,
            "constraint"
        },
        { "ALTER TABLE public.mtg_rule_texts ADD COLUMN updated_at timestamp(0) without time zone;", "column" },
        { "ALTER TABLE public.mtg_rule_texts ALTER COLUMN body TYPE character varying(255);", "column" },
        { "ALTER TABLE public.mtg_rule_texts ALTER COLUMN examples SET DEFAULT '[]'::jsonb;", "column" },
        { "ALTER TABLE public.mtg_rule_texts ALTER COLUMN number DROP NOT NULL;", "column" },
        { "ALTER TABLE public.mtg_rule_texts ENABLE ROW LEVEL SECURITY;", "table" },
        {
            """
            CREATE FUNCTION public.rule_texts_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER rule_texts_extra BEFORE INSERT ON public.mtg_rule_texts
                FOR EACH ROW EXECUTE FUNCTION public.rule_texts_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE rule_texts_extra AS ON DELETE TO public.mtg_rule_texts DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY rule_texts_extra ON public.mtg_rule_texts USING (true);", "policy" }
    };

    /// <summary>
    /// Each difference from v1 is refused in preflight with its object class, changes nothing,
    /// and is diagnosed by one <c>2176</c> event that carries no row data or connection detail.
    /// </summary>
    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await InsertRuleTextRowsAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(tamperSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesTextShapeStep.ShapeMismatchReason, objectClass);
    }

    /// <summary>
    /// A rule text table left behind without the ruleset tables (dropped with a cascade, which
    /// takes its foreign key) is a partial set: the rules step would create its tables, but the
    /// text step's preflight refuses the table that has lost its foreign key as
    /// <c>constraint</c> before anything changes.
    /// </summary>
    [Fact]
    public async Task ATextTableWithoutTheRulesetTablesIsRefusedWithoutChanges()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_rule_entries, public.mtg_rulesets CASCADE;", Cancellation);
        await SetShapeRowAsync(fixture, RulesShape.ShapeName, null, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesTextShapeStep.ShapeMismatchReason, "constraint");
        Assert.True(await fixture.ScalarAdminAsync<bool>("SELECT to_regclass('public.mtg_rulesets') IS NULL", Cancellation));
    }

    /// <summary>A rule text table the migration role does not own is refused as ownership in preflight, by event <c>2177</c>.</summary>
    [Fact]
    public async Task ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync("ALTER TABLE public.mtg_rule_texts OWNER TO CURRENT_USER;", Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => MigrateAsync(fixture, Cancellation, logs));

        Assert.Equal(
            (RulesTextShapeStep.OwnershipReason, RulesTextShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2177);
        Assert.Equal(
            ("PlaytestRulesTextShapeOwnershipRefused", "lifecycle", "migrate", "refused", RulesTextShapeStep.OwnershipReason, (object?)1),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["manifestVersion"]));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2172 or 2173 or 2174 or 2175 or 2176);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
    }

    /// <summary>Another relation or type already holding a name the create would add is refused before any change.</summary>
    [Theory]
    [InlineData("CREATE SEQUENCE public.mtg_rule_texts_pkey;", RulesTextShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE SEQUENCE public.mtg_rule_texts_ruleset_id_number_index;", RulesTextShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE TYPE public.mtg_rule_texts AS ENUM ('text');", RulesTextShapeStep.TypeCollisionObjectClass)]
    [InlineData("CREATE DOMAIN public.mtg_rule_texts AS text;", RulesTextShapeStep.TypeCollisionObjectClass)]
    public async Task ANameTheCreateWouldAddIsRefusedBeforeAnyChange(string sql, string objectClass)
    {
        await MigrateWithoutTheTextTableAsync();
        await fixture.ExecuteMigratorAsync(sql, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesTextShapeStep.NameCollisionReason, objectClass);
    }

    /// <summary>
    /// The plan reads <c>pg_catalog</c> alone: on a migrated database it answers verify, and
    /// without the table it answers create, leaving the database as it was.
    /// </summary>
    [Fact]
    public async Task ThePlanReadsOnly()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using (var connection = new NpgsqlConnection(fixture.MigratorConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            var before = await fixture.DumpDatabaseAsync(Cancellation);
            Assert.Equal(
                RulesTextShapeAction.Verify,
                await RulesTextShapeStep.PlanAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation));
            Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        }

        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_rule_texts;", Cancellation);
        await using (var connection = new NpgsqlConnection(fixture.MigratorConnectionString))
        {
            await connection.OpenAsync(Cancellation);
            var before = await fixture.DumpDatabaseAsync(Cancellation);
            Assert.Equal(
                RulesTextShapeAction.Create,
                await RulesTextShapeStep.PlanAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation));
            Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        }
    }

    // Order and registration.

    /// <summary>
    /// In the production step list the rules text step runs at 950, right after the rules step
    /// at 900, and owns <c>mtg_rule_texts</c> once in the fact check.
    /// </summary>
    [Fact]
    public async Task TheRulesTextStepRunsRightAfterTheRulesStep()
    {
        await using var services = CreateServices(fixture, RuntimeMode.Migrate);
        var steps = services.GetServices<IMigrationStep>().OrderBy(static step => step.Order).ToList();

        var text = Assert.Single(steps, static step => step is RulesTextShapeStep);
        var index = steps.IndexOf(text);
        Assert.Equal(950, MigrationStepOrder.RulesTextShape);
        Assert.Equal(MigrationStepOrder.RulesTextShape, text.Order);
        Assert.IsType<RulesShapeStep>(steps[index - 1]);
        Assert.All(steps.Skip(index + 1), static step => Assert.True(step.Order > MigrationStepOrder.RulesTextShape));
        Assert.Equal(
            [new OwnedTable("public", "mtg_rule_texts")],
            services.GetServices<OwnedTable>().Where(static table => table.QualifiedName == RulesTextShape.RuleTexts));
    }

    // Grants and facts.

    /// <summary>
    /// The step revokes only <c>mtg_rule_texts</c> and grants exactly <c>SELECT</c> and
    /// <c>INSERT</c> on it; its five facts forbid every other privilege, <c>UPDATE</c> and
    /// <c>REFERENCES</c> on any column too, and the grant list passes them.
    /// </summary>
    [Fact]
    public void TheGrantListAndFactsAreFixed()
    {
        const string Role = "\"grimoire_web\"";
        var step = Step();

        Assert.Equal(
            [
                $"REVOKE ALL ON TABLE public.mtg_rule_texts FROM {Role}",
                $"GRANT SELECT, INSERT ON TABLE public.mtg_rule_texts TO {Role}"
            ],
            step.GrantStatements(Role));
        Assert.Equal(
            [("public.mtg_rule_texts", "SELECT,INSERT")],
            RulesTextShapeStep.GrantList.Select(static entry => (entry.Table, string.Join(",", entry.Privileges))));

        var facts = step.PrivilegeFacts;
        Assert.Equal(5, facts.Count);
        foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER" })
        {
            var fact = Assert.Single(facts, fact => fact.Violation == RulesTextShapeStep.HoldsViolation(privilege));
            Assert.Contains($"has_table_privilege(@role, 'public.mtg_rule_texts', '{privilege}')", fact.ViolationSql, StringComparison.Ordinal);
            Assert.Equal(
                privilege is "UPDATE" or "REFERENCES",
                fact.ViolationSql.Contains($"has_any_column_privilege(@role, 'public.mtg_rule_texts', '{privilege}')", StringComparison.Ordinal));
        }

        Assert.Equal(facts, ((IMigrationStep)step).PrivilegeFactsFor(new HashSet<int> { MigrationStepOrder.RulesShape, MigrationStepOrder.RulesTextShape }));
        Assert.Equal([new OwnedTable("public", "mtg_rule_texts")], RulesTextShape.OwnedTables);
        Assert.Equal("rules_text", RulesTextShape.ShapeName);
        Assert.Equal(1, RulesTextShape.ManifestVersionNumber);
    }

    /// <summary>
    /// The web role holds exactly <c>SELECT</c> and <c>INSERT</c> on <c>mtg_rule_texts</c>,
    /// reads and inserts text rows, and can change, delete, truncate, alter, or restamp none of
    /// them. A second run converges on the same privileges.
    /// </summary>
    [Fact]
    public async Task TheWebRoleMayOnlyReadAndInsertTextRows()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);

        Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, RulesTextShape.RuleTexts, Cancellation));
        Assert.Empty(await ViolationsAsync(fixture, Step().PrivilegeFacts, Cancellation));
        await MigrateAsync(fixture, Cancellation);
        Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, RulesTextShape.RuleTexts, Cancellation));

        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            $"""
            SELECT count(*) FROM public.mtg_rule_texts;
            INSERT INTO public.mtg_rule_texts (id, ruleset_id, number, body, examples, inserted_at)
            VALUES ('c5000000-0000-4000-8000-000000000009', '{LatestRuleset}', '100', 'Synthetic placeholder.', '[]', now());
            """);
        var digest = await RuleTextRowDigestAsync(fixture, Cancellation);
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_rule_texts SET body = body WHERE false",
                     "DELETE FROM public.mtg_rule_texts WHERE false",
                     "TRUNCATE public.mtg_rule_texts",
                     "ALTER TABLE public.mtg_rule_texts ADD COLUMN extra text",
                     "CREATE INDEX web_rule_texts_index ON public.mtg_rule_texts (body)",
                     "UPDATE grimoire_platform.shape_versions SET manifest_version = 'v0' WHERE shape = 'rules_text'"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(denied.SqlState is PostgresErrorCodes.InsufficientPrivilege, $"{sql}: {denied.SqlState}");
        }

        Assert.Equal(digest, await RuleTextRowDigestAsync(fixture, Cancellation));
    }

    public static TheoryData<string, string> ForbiddenPrivileges()
    {
        var data = new TheoryData<string, string>();
        foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER" })
        {
            data.Add($"GRANT {privilege} ON TABLE public.mtg_rule_texts TO PUBLIC;", RulesTextShapeStep.HoldsViolation(privilege));
        }

        data.Add("GRANT UPDATE (body) ON TABLE public.mtg_rule_texts TO PUBLIC;", RulesTextShapeStep.HoldsViolation("UPDATE"));
        data.Add("GRANT REFERENCES (id) ON TABLE public.mtg_rule_texts TO PUBLIC;", RulesTextShapeStep.HoldsViolation("REFERENCES"));
        return data;
    }

    /// <summary>
    /// Each forbidden privilege that <c>migrate</c>'s own revoke cannot remove (a grant to
    /// PUBLIC) fails the fact check with a violation naming the table and the privilege, and
    /// the failed run rolls its grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(ForbiddenPrivileges))]
    public async Task AnExcessPrivilegeFailsTheFactCheck(string tamperSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrateAsync(fixture, Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    private static RulesTextShapeStep Step() => new(NullLogger<RulesTextShapeStep>.Instance);

    private async Task AssertRefusedWithoutChangesAsync(string reason, string objectClass)
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => MigrateAsync(fixture, Cancellation, logs));

        Assert.Equal((reason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2176);
        Assert.Equal(
            ("PlaytestRulesTextShapeRefused", "lifecycle", "migrate", "refused", reason, objectClass, (object?)1),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"]));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2170 or 2171 or 2172 or 2173 or 2174 or 2175 or 2177);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
        AssertNoRowData(logs);
    }

    /// <summary>A migrated database without the rule text table or its shape row, so the next run creates them.</summary>
    private async Task MigrateWithoutTheTextTableAsync()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_rule_texts;", Cancellation);
        await SetShapeRowAsync(fixture, RulesTextShape.ShapeName, null, Cancellation);
    }

    private async Task<string?> ShapeVersionAsync() =>
        (await StampAsync())?.Split('@')[0];

    private async Task<string?> StampAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version || '@' || stamped_at::text FROM grimoire_platform.shape_versions WHERE shape = 'rules_text'",
            connection);
        return await command.ExecuteScalarAsync(Cancellation) as string;
    }

    private async Task<string?> MismatchAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await RulesTextShape.MismatchAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);
    }

    private async Task<IReadOnlyCollection<string>> ProjectAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await SchemaProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            RulesTextShape.QualifiedTableNames,
            [],
            Cancellation);
        return [.. snapshot.CanonicalLines()];
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
