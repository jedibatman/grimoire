using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Persistence;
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
/// The <c>migrate</c> rules shape step and its grants and facts, through the production
/// <c>migrate</c> with the step the feature registers, against a real PostgreSQL 16 server: create, exact verify with rows, every refusal by object class and by ownership, the
/// step order, the shape events <c>2170</c>–<c>2173</c>, and the web role's privileges on the
/// two ruleset and two banlist tables.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class RulesShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    /// <summary>Both ruleset tables, after the rule text table whose foreign key needs <c>mtg_rulesets</c>.</summary>
    private const string DropAllTables = "DROP TABLE public.mtg_rule_texts, public.mtg_rule_entries, public.mtg_rulesets;";

    private const string ReadAndInsert =
        "SELECT=True,INSERT=True,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create and verify.

    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeAndIsStamped()
    {
        await fixture.ResetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal("v1", RulesShape.ManifestVersion);
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            RulesShape.Manifest.Lines.Order(StringComparer.Ordinal),
            (await ProjectRulesAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Repeat(PostgreSqlFixture.MigratorRole, 2), await OwnersAsync());

        var created = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2170);
        Assert.Equal(
            ("PlaytestRulesShapeCreated", "lifecycle", "migrate", "created", (object?)1),
            (created.EventId.Name, created.Properties["traceId"] as string, created.Properties["route"] as string,
                created.Properties["outcome"] as string, created.Properties["manifestVersion"]));
        Assert.IsType<double>(created.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2171 or 2172 or 2173);
        AssertNoCredentials(fixture, created);
    }

    /// <summary>
    /// The manifest declares the two tables with the columns, defaults, checks, cascade, and
    /// named indexes the import map copies unchanged.
    /// </summary>
    [Fact]
    public void TheManifestDeclaresTheColumnsChecksCascadeAndNamedIndexes()
    {
        var shape = RulesShape.Manifest.Shape;
        Assert.Equal(["public.mtg_rule_entries", "public.mtg_rulesets"], shape.QualifiedTableNames);
        Assert.Empty(shape.Extensions);
        Assert.Empty(shape.Triggers);
        Assert.Empty(shape.Rules);
        Assert.Empty(shape.Policies);

        Assert.Equal(
            ["mtg_rule_entries.ruleset_id->mtg_rulesets:c"],
            shape.Constraints
                .Where(static constraint => constraint.Type == "f")
                .Select(static constraint =>
                    $"{constraint.Table}.{string.Join(",", constraint.Columns)}->{constraint.ReferencedTable}:{constraint.OnDelete}"));
        Assert.Equal(
            ["mtg_rule_entries_pkey", "mtg_rulesets_pkey"],
            shape.Constraints
                .Where(static constraint => constraint.Type == "p")
                .Select(static constraint => constraint.Name)
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            [
                "mtg_rulesets_source_kind_must_be_known:CHECK (source_kind::text = ANY (ARRAY['url'::character varying, 'file'::character varying]::text[]))",
                "mtg_rulesets_status_must_be_known:CHECK (status::text = ANY (ARRAY['started'::character varying, 'completed'::character varying, 'failed'::character varying]::text[]))"
            ],
            shape.Constraints
                .Where(static constraint => constraint.Type == "c")
                .Select(static constraint => $"{constraint.Name}:{constraint.Definition}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(5, shape.Constraints.Count);

        Assert.Equal(
            [
                "mtg_rule_entries.mtg_rule_entries_number_index:(number)",
                "mtg_rule_entries.mtg_rule_entries_pkey:unique(id)",
                "mtg_rule_entries.mtg_rule_entries_ruleset_id_index:(ruleset_id)",
                "mtg_rule_entries.mtg_rule_entries_ruleset_id_number_index:unique(ruleset_id,number)",
                "mtg_rulesets.mtg_rulesets_pkey:unique(id)",
                "mtg_rulesets.mtg_rulesets_rules_version_index:(rules_version)",
                "mtg_rulesets.mtg_rulesets_source_sha256_parser_version_index:unique(source_sha256,parser_version)",
                "mtg_rulesets.mtg_rulesets_status_index:(status)"
            ],
            shape.Indexes
                .Select(static index =>
                    $"{index.Table}.{index.Name}:{(index.Unique ? "unique" : "")}({string.Join(",", index.Keys)})")
                .Order(StringComparer.Ordinal));
        Assert.All(shape.Indexes, static index => Assert.Null(index.Predicate));

        var columns = shape.Columns.ToDictionary(static column => $"{column.Table}.{column.Name}", StringComparer.Ordinal);
        Assert.Equal(24, columns.Count);
        Assert.Equal(("uuid", -1, true, null), Describe(columns["mtg_rulesets.id"]));
        Assert.Equal(("uuid", -1, true, null), Describe(columns["mtg_rule_entries.ruleset_id"]));
        Assert.Equal(("int4", -1, true, "0"), Describe(columns["mtg_rulesets.rule_count"]));
        Assert.Equal(("int4", -1, true, "0"), Describe(columns["mtg_rulesets.heading_count"]));
        Assert.Equal(("date", -1, false, null), Describe(columns["mtg_rulesets.effective_date"]));
        Assert.Equal(("text", -1, true, null), Describe(columns["mtg_rulesets.source_uri"]));
        Assert.Equal(("text", -1, false, null), Describe(columns["mtg_rulesets.error_summary"]));
        Assert.Equal(("varchar", 259, true, null), Describe(columns["mtg_rulesets.source_sha256"]));
        Assert.Equal(("varchar", 259, false, null), Describe(columns["mtg_rule_entries.parent_number"]));
        Assert.Equal(("text", -1, false, null), Describe(columns["mtg_rule_entries.title"]));
        Assert.Equal(("int4", -1, true, null), Describe(columns["mtg_rule_entries.order_index"]));
        foreach (var timestamp in new[]
                 {
                     "mtg_rulesets.ingested_at", "mtg_rulesets.inserted_at", "mtg_rulesets.updated_at",
                     "mtg_rule_entries.inserted_at", "mtg_rule_entries.updated_at"
                 })
        {
            Assert.Equal(("timestamp", 0, true, null), Describe(columns[timestamp]));
        }

        static (string, int, bool, string?) Describe(ColumnShape column) =>
            (column.TypeName, column.TypeModifier, column.NotNull, column.Default);
    }

    /// <summary>
    /// A second run on a database whose two tables hold rows verifies them without DDL, keeps
    /// every row, leaves the <c>rules</c> row and its stamp as they were, and logs <c>2171</c>.
    /// </summary>
    [Fact]
    public async Task ASecondRunVerifiesTheShapeAndKeepsEveryRow()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        var rows = await RulesRowDigestAsync(fixture, Cancellation);
        var row = await ReadShapeRowAsync();
        var shape = await ProjectRulesAsync();
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal(rows, await RulesRowDigestAsync(fixture, Cancellation));
        Assert.Equal(row, await ReadShapeRowAsync());
        Assert.Equal(shape.Order(StringComparer.Ordinal), (await ProjectRulesAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(3L, await CountAsync("mtg_rulesets"));
        Assert.Equal(3L, await CountAsync("mtg_rule_entries"));
        var verified = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2171);
        Assert.Equal(
            ("PlaytestRulesShapeVerified", "lifecycle", "migrate", "verified", (object?)1),
            (verified.EventId.Name, verified.Properties["traceId"] as string, verified.Properties["route"] as string,
                verified.Properties["outcome"] as string, verified.Properties["manifestVersion"]));
        Assert.IsType<double>(verified.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2170 or 2172 or 2173);
        AssertNoCredentials(fixture, verified);
        AssertNoRowData(logs);
    }

    /// <summary>A missing or different <c>rules</c> row on verified tables is stamped v1 again.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("v0")]
    [InlineData("v2")]
    public async Task AMissingOrDifferentRowOnVerifiedTablesIsRestamped(string? version)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await SetShapeRowAsync(fixture, RulesShape.ShapeName, version, Cancellation);

        await MigrateAsync(fixture, Cancellation);

        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
    }

    /// <summary>Deleting a ruleset removes its entries and no other ruleset's.</summary>
    [Fact]
    public async Task DeletingARulesetCascadesToItsEntries()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);

        await fixture.ExecuteMigratorAsync($"DELETE FROM public.mtg_rulesets WHERE id = '{LatestRuleset}';", Cancellation);

        Assert.Equal(1L, await CountAsync("mtg_rule_entries"));
        Assert.Equal(
            1L,
            await fixture.ScalarAdminAsync<long>(
                $"SELECT count(*) FROM public.mtg_rule_entries WHERE ruleset_id = '{OlderRuleset}'",
                Cancellation));
    }

    /// <summary>The checks and unique indexes hold: unknown kinds and statuses, a repeated source, and a repeated rule number are refused.</summary>
    [Theory]
    [InlineData("UPDATE public.mtg_rulesets SET source_kind = 'manual' WHERE id = '" + "c1000000-0000-4000-8000-000000000001" + "'", "23514")]
    [InlineData("UPDATE public.mtg_rulesets SET status = 'pending' WHERE id = '" + "c1000000-0000-4000-8000-000000000001" + "'", "23514")]
    [InlineData("UPDATE public.mtg_rulesets SET source_sha256 = repeat('b', 64) WHERE id = '" + "c1000000-0000-4000-8000-000000000001" + "'", "23505")]
    [InlineData("UPDATE public.mtg_rule_entries SET number = '100' WHERE id = 'c2000000-0000-4000-8000-000000000002'", "23505")]
    [InlineData("UPDATE public.mtg_rule_entries SET ruleset_id = gen_random_uuid() WHERE id = 'c2000000-0000-4000-8000-000000000002'", "23503")]
    public async Task TheChecksAndUniqueIndexesHold(string sql, string sqlState)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => fixture.ExecuteMigratorAsync(sql, Cancellation));

        Assert.Equal(sqlState, refused.SqlState);
    }

    // Refusals.

    public static TheoryData<string> PartialSets() => new()
    {
        "DROP TABLE public.mtg_rule_entries;",
        "DROP TABLE public.mtg_rulesets CASCADE;"
    };

    /// <summary>
    /// One table without the other is refused as <c>table</c> before grants, changes nothing,
    /// and is diagnosed by one <c>2172</c> event. The cascade also drops the rule text foreign
    /// key, but the rules step's preflight runs first and refuses first.
    /// </summary>
    [Theory]
    [MemberData(nameof(PartialSets))]
    public async Task APartialTableSetIsRefusedWithoutChanges(string dropSql)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(dropSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesShapeStep.ShapeMismatchReason, "table");
    }

    public static TheoryData<string, string> Mismatches() => new()
    {
        { "DROP INDEX public.mtg_rule_entries_ruleset_id_number_index;", "index" },
        {
            """
            DROP INDEX public.mtg_rulesets_source_sha256_parser_version_index;
            CREATE INDEX mtg_rulesets_source_sha256_parser_version_index
                ON public.mtg_rulesets (source_sha256, parser_version);
            """,
            "index"
        },
        {
            """
            DROP INDEX public.mtg_rule_entries_number_index;
            CREATE INDEX mtg_rule_entries_number_index ON public.mtg_rule_entries (number) WHERE depth = 0;
            """,
            "index"
        },
        { "CREATE INDEX mtg_rulesets_extra_index ON public.mtg_rulesets (source_kind);", "index" },
        { "ALTER TABLE public.mtg_rule_entries DROP CONSTRAINT mtg_rule_entries_ruleset_id_fkey;", "constraint" },
        {
            """
            ALTER TABLE public.mtg_rule_entries DROP CONSTRAINT mtg_rule_entries_ruleset_id_fkey;
            ALTER TABLE public.mtg_rule_entries ADD CONSTRAINT mtg_rule_entries_ruleset_id_fkey
                FOREIGN KEY (ruleset_id) REFERENCES public.mtg_rulesets(id) ON DELETE RESTRICT;
            """,
            "constraint"
        },
        { "ALTER TABLE public.mtg_rulesets DROP CONSTRAINT mtg_rulesets_status_must_be_known;", "constraint" },
        {
            """
            ALTER TABLE public.mtg_rulesets DROP CONSTRAINT mtg_rulesets_source_kind_must_be_known;
            ALTER TABLE public.mtg_rulesets ADD CONSTRAINT mtg_rulesets_source_kind_must_be_known
                CHECK (source_kind IN ('url', 'file', 'manual'));
            """,
            "constraint"
        },
        { "ALTER TABLE public.mtg_rule_entries ADD CONSTRAINT depth_nonnegative CHECK (depth >= 0);", "constraint" },
        { "ALTER TABLE public.mtg_rule_entries ADD COLUMN body text;", "column" },
        { "ALTER TABLE public.mtg_rulesets DROP COLUMN error_summary;", "column" },
        { "ALTER TABLE public.mtg_rulesets ALTER COLUMN rule_count DROP DEFAULT;", "column" },
        { "ALTER TABLE public.mtg_rulesets ALTER COLUMN source_uri TYPE character varying(255);", "column" },
        { "ALTER TABLE public.mtg_rulesets ALTER COLUMN ingested_at TYPE timestamp(6) without time zone;", "column" },
        { "ALTER TABLE public.mtg_rule_entries ALTER COLUMN parent_number SET DEFAULT '0';", "column" },
        { "ALTER TABLE public.mtg_rule_entries ALTER COLUMN number DROP NOT NULL;", "column" },
        { "ALTER TABLE public.mtg_rulesets ENABLE ROW LEVEL SECURITY;", "table" },
        {
            """
            CREATE FUNCTION public.rules_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER rules_extra BEFORE INSERT ON public.mtg_rule_entries
                FOR EACH ROW EXECUTE FUNCTION public.rules_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE rulesets_extra AS ON DELETE TO public.mtg_rulesets DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY entries_extra ON public.mtg_rule_entries USING (true);", "policy" }
    };

    /// <summary>
    /// Each difference from v1 is refused with its object class, changes nothing, and is
    /// diagnosed by one <c>2172</c> event that carries no row data or connection detail.
    /// </summary>
    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(tamperSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesShapeStep.ShapeMismatchReason, objectClass);
    }

    /// <summary>A ruleset table the migration role does not own is refused as ownership in preflight, by event <c>2173</c>.</summary>
    [Theory]
    [InlineData("mtg_rulesets")]
    [InlineData("mtg_rule_entries")]
    public async Task ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership(string table)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync($"ALTER TABLE public.{table} OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync();
    }

    /// <summary>
    /// With only one table left, a table the migration role does not own is still refused as
    /// ownership, before the partial set is.
    /// </summary>
    [Fact]
    public async Task OwnershipIsCheckedBeforeThePartialSet()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.mtg_rule_entries;", Cancellation);
        await fixture.ExecuteAdminAsync("ALTER TABLE public.mtg_rulesets OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync();
    }

    /// <summary>
    /// The plan reads <c>pg_catalog</c> alone: on a migrated database it answers verify and
    /// leaves the database as it was.
    /// </summary>
    [Fact]
    public async Task ThePlanReadsOnlyAndAnswersVerifyOnAMigratedDatabase()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var action = await RulesShapeStep.PlanAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);

        Assert.Equal(RulesShapeAction.Verify, action);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>Another relation or type already holding a name the create would add is refused before any change.</summary>
    [Theory]
    [InlineData("CREATE SEQUENCE public.mtg_rulesets_status_index;", RulesShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE SEQUENCE public.mtg_rule_entries_pkey;", RulesShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE SEQUENCE public.mtg_rulesets_source_sha256_parser_version_index;", RulesShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE TYPE public.mtg_rulesets AS ENUM ('ruleset');", RulesShapeStep.TypeCollisionObjectClass)]
    [InlineData("CREATE DOMAIN public.mtg_rule_entries AS text;", RulesShapeStep.TypeCollisionObjectClass)]
    public async Task ANameTheCreateWouldAddIsRefusedBeforeAnyChange(string sql, string objectClass)
    {
        await MigrateWithoutRulesTablesAsync();
        await fixture.ExecuteMigratorAsync(sql, Cancellation);
        await AssertRefusedWithoutChangesAsync(RulesShapeStep.NameCollisionReason, objectClass);
    }

    /// <summary>
    /// With both tables and the <c>rules</c> row gone, the next run creates the shape again and
    /// stamps the row.
    /// </summary>
    [Fact]
    public async Task ADatabaseWithoutTheRulesTablesGetsThemOnTheNextRun()
    {
        await MigrateWithoutRulesTablesAsync();
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2170);
        Assert.Null(await MismatchAsync());
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
    }

    // Order and registration.

    /// <summary>
    /// In the production step list the rules step runs at 900, right after the analytics step at
    /// 850, which follows the deck step at 800, and owns each of the two ruleset tables once in
    /// the fact check.
    /// </summary>
    [Fact]
    public async Task TheRulesStepRunsAfterTheDeckAndAnalyticsSteps()
    {
        await using var services = CreateServices(fixture, RuntimeMode.Migrate);
        var steps = services.GetServices<IMigrationStep>().OrderBy(static step => step.Order).ToList();

        var rules = Assert.Single(steps, static step => step is RulesShapeStep);
        var index = steps.IndexOf(rules);
        Assert.Equal(900, MigrationStepOrder.RulesShape);
        Assert.Equal(MigrationStepOrder.RulesShape, rules.Order);
        Assert.True(MigrationStepOrder.DeckShape < MigrationStepOrder.RulesShape);
        Assert.True(MigrationStepOrder.AnalyticsShape < MigrationStepOrder.RulesShape);
        Assert.IsType<AnalyticsShapeStep>(steps[index - 1]);
        Assert.Contains(steps.Take(index), static step => step is DeckShapeStep);
        Assert.All(steps.Take(index), static step => Assert.True(step.Order < MigrationStepOrder.RulesShape));
        Assert.All(steps.Skip(index + 1), static step => Assert.True(step.Order > MigrationStepOrder.RulesShape));
        Assert.Equal(
            ["mtg_rule_entries", "mtg_rulesets"],
            services.GetServices<OwnedTable>()
                .Where(static table => RulesShape.QualifiedTableNames.Contains(table.QualifiedName))
                .Select(static table => table.Name)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// The persistence registers the step and its two owned tables itself, and registering the
    /// step or the persistence twice adds each registration once.
    /// </summary>
    [Fact]
    public async Task RegisteringTwiceChangesNothing()
    {
        var services = new ServiceCollection();
        services.AddPlaytestPersistence();
        var count = services.Count;
        Assert.Single(services, static descriptor =>
            descriptor.ServiceType == typeof(IMigrationStep) && descriptor.ImplementationType == typeof(RulesShapeStep));

        services.AddRulesShapeStep();
        Assert.Equal(count, services.Count);

        services.AddPlaytestPersistence();
        services.AddRulesShapeStep();

        Assert.Equal(count, services.Count);
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(RulesShapeStep));
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(RulesTextShapeStep));
        Assert.Single(services, static descriptor => descriptor.ImplementationInstance is OwnedTable table &&
                                                     RulesTextShape.QualifiedTableNames.Contains(table.QualifiedName));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IPlaytestingAvailabilityProbe));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IPlaytestRulesetReader));
        Assert.Equal(2, services.Count(static descriptor => descriptor.ImplementationInstance is OwnedTable table &&
                                                            RulesShape.QualifiedTableNames.Contains(table.QualifiedName)));
        await using var provider = CreateServices(fixture, RuntimeMode.Migrate);
        Assert.Single(provider.GetServices<IMigrationStep>(), static step => step is RulesShapeStep);
    }

    // Grants and facts.

    /// <summary>
    /// With the step registered, the web role holds exactly <c>SELECT</c> and <c>INSERT</c> on
    /// the two ruleset and two banlist tables (the banlist <c>SELECT</c> from the deck step),
    /// can read and insert ruleset rows, and can change, delete, truncate, alter, or restamp
    /// none of them. A second run converges on the same privileges.
    /// </summary>
    [Fact]
    public async Task TheWebRoleMayOnlyReadAndInsertTheFourTables()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertRulesetRowsAsync(fixture, Cancellation);

        foreach (var table in RulesShapeStep.FactTables)
        {
            Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, table, Cancellation));
        }

        Assert.Empty(await ViolationsAsync(fixture, Facts(), Cancellation));
        await MigrateAsync(fixture, Cancellation);
        foreach (var table in RulesShapeStep.FactTables)
        {
            Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, table, Cancellation));
        }

        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            $"""
            SELECT count(*) FROM public.mtg_rulesets;
            SELECT count(*) FROM public.mtg_rule_entries;
            INSERT INTO public.mtg_rulesets (id, rules_version, source_kind, source_uri, source_sha256, parser_version,
                status, ingested_at, inserted_at, updated_at)
            VALUES ('c1000000-0000-4000-8000-000000000009', 'web-insert', 'file', 'web.txt', repeat('9', 64),
                'structural-v1', 'completed', now(), now(), now());
            INSERT INTO public.mtg_rule_entries (id, ruleset_id, number, depth, order_index, entry_digest, inserted_at, updated_at)
            VALUES ('c2000000-0000-4000-8000-000000000009', 'c1000000-0000-4000-8000-000000000009', '100', 0, 0,
                repeat('9', 64), now(), now());
            INSERT INTO public.mtg_banlist_snapshots (id, format, source_kind, source_uri, source_version, source_sha256,
                status, entry_count, unresolved_entry_count, ingested_at, inserted_at, updated_at)
            VALUES ('c3000000-0000-4000-8000-000000000001', 'commander', 'manual', 'manual', 'v', repeat('9', 64),
                'completed', 1, 1, now(), now(), now());
            INSERT INTO public.mtg_banlist_entries (id, banlist_snapshot_id, format, source_name, normalized_name,
                restriction_kind, resolution_status, inserted_at, updated_at)
            VALUES ('c3000000-0000-4000-8000-000000000002', 'c3000000-0000-4000-8000-000000000001', 'commander',
                'Probe Card', 'probe card', 'banned', 'unresolved', now(), now());
            """);
        var digest = await RulesRowDigestAsync(fixture, Cancellation);
        foreach (var sql in new[]
                 {
                     "UPDATE public.mtg_rulesets SET status = 'failed' WHERE false",
                     "DELETE FROM public.mtg_rulesets WHERE false",
                     "UPDATE public.mtg_rule_entries SET title = title WHERE false",
                     "DELETE FROM public.mtg_rule_entries WHERE false",
                     "TRUNCATE public.mtg_rule_entries",
                     "UPDATE public.mtg_banlist_snapshots SET status = 'failed' WHERE false",
                     "DELETE FROM public.mtg_banlist_entries WHERE false",
                     "TRUNCATE public.mtg_banlist_entries",
                     "ALTER TABLE public.mtg_rulesets ADD COLUMN extra text",
                     "CREATE INDEX web_rules_index ON public.mtg_rule_entries (title)",
                     "UPDATE grimoire_platform.shape_versions SET manifest_version = 'v0' WHERE shape = 'rules'"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(denied.SqlState is PostgresErrorCodes.InsufficientPrivilege, $"{sql}: {denied.SqlState}");
        }

        Assert.Equal(digest, await RulesRowDigestAsync(fixture, Cancellation));
    }

    public static TheoryData<string, string> ForbiddenPrivileges()
    {
        var data = new TheoryData<string, string>();
        foreach (var table in RulesShapeStep.FactTables)
        {
            foreach (var privilege in new[] { "UPDATE", "DELETE", "TRUNCATE", "REFERENCES", "TRIGGER" })
            {
                data.Add($"GRANT {privilege} ON TABLE {table} TO PUBLIC;", RulesShapeStep.HoldsViolation(table, privilege));
            }
        }

        data.Add("GRANT UPDATE (title) ON TABLE public.mtg_rule_entries TO PUBLIC;",
            RulesShapeStep.HoldsViolation(RulesShape.RuleEntries, "UPDATE"));
        data.Add("GRANT REFERENCES (id) ON TABLE public.mtg_rulesets TO PUBLIC;",
            RulesShapeStep.HoldsViolation(RulesShape.Rulesets, "REFERENCES"));
        data.Add("GRANT UPDATE (status) ON TABLE public.mtg_banlist_snapshots TO PUBLIC;",
            RulesShapeStep.HoldsViolation(RulesShape.BanlistSnapshots, "UPDATE"));
        data.Add("GRANT REFERENCES (oracle_card_id) ON TABLE public.mtg_banlist_entries TO PUBLIC;",
            RulesShapeStep.HoldsViolation(RulesShape.BanlistEntries, "REFERENCES"));
        return data;
    }

    /// <summary>
    /// Each forbidden privilege that <c>migrate</c>'s own revokes cannot remove (a grant to
    /// PUBLIC) fails the fact check with a violation naming the table and the privilege, and
    /// the failed run rolls its grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(ForbiddenPrivileges))]
    public async Task AForbiddenPrivilegeFailsTheFactCheck(string tamperSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrateAsync(fixture, Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
    }

    /// <summary>
    /// With the rules step registered, the deck step's facts require its four-entry list: a
    /// revoked entry is a violation by object class, and the next <c>migrate</c> restores it.
    /// </summary>
    [Fact]
    public async Task ARevokedGrantIsRestoredByTheNextRun()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(
            $"""
            REVOKE INSERT ON TABLE public.mtg_rule_entries FROM {PostgreSqlFixture.WebRole};
            REVOKE INSERT ON TABLE public.mtg_banlist_entries FROM {PostgreSqlFixture.WebRole};
            """,
            Cancellation);
        var deckFacts = new DeckShapeStep(NullLogger<DeckShapeStep>.Instance)
            .PrivilegeFactsFor(new HashSet<int> { MigrationStepOrder.DeckShape, MigrationStepOrder.RulesShape });

        Assert.Equal(
            [DeckShapeStep.LacksRulesetGrantViolation, DeckShapeStep.LacksBanlistInsertViolation],
            await ViolationsAsync(fixture, deckFacts, Cancellation));

        await MigrateAsync(fixture, Cancellation);
        Assert.Empty(await ViolationsAsync(fixture, deckFacts, Cancellation));
        Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, RulesShape.RuleEntries, Cancellation));
        Assert.Equal(ReadAndInsert, await PrivilegesAsync(fixture, RulesShape.BanlistEntries, Cancellation));
    }

    private static IReadOnlyList<PrivilegeFact> Facts() =>
        new RulesShapeStep(NullLogger<RulesShapeStep>.Instance).PrivilegeFacts;

    private async Task AssertRefusedWithoutChangesAsync(string reason, string objectClass)
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => MigrateAsync(fixture, Cancellation, logs));

        Assert.Equal((reason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2172);
        Assert.Equal(
            ("PlaytestRulesShapeRefused", "lifecycle", "migrate", "refused", reason, objectClass, (object?)1),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"]));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2170 or 2171 or 2173);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
        AssertNoRowData(logs);
    }

    private async Task AssertOwnershipRefusedAsync()
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => MigrateAsync(fixture, Cancellation, logs));

        Assert.Equal(
            (RulesShapeStep.OwnershipReason, RulesShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2173);
        Assert.Equal(
            ("PlaytestRulesShapeOwnershipRefused", "lifecycle", "migrate", "refused", RulesShapeStep.OwnershipReason, (object?)1),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["manifestVersion"]));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2170 or 2171 or 2172);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
    }

    /// <summary>
    /// A migrated database without the two ruleset tables, the rule text table, or their shape
    /// rows, so the next run creates them.
    /// </summary>
    private async Task MigrateWithoutRulesTablesAsync()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(DropAllTables, Cancellation);
        await SetShapeRowAsync(fixture, RulesShape.ShapeName, null, Cancellation);
        await SetShapeRowAsync(fixture, RulesTextShape.ShapeName, null, Cancellation);
    }

    private Task<long> CountAsync(string table) =>
        fixture.ScalarAdminAsync<long>($"SELECT count(*) FROM public.{table}", Cancellation);

    private Task<string[]> OwnersAsync() =>
        fixture.ScalarAdminAsync<string[]>(
            """
            SELECT array_agg(pg_catalog.pg_get_userbyid(relowner)::text ORDER BY relname)
            FROM pg_catalog.pg_class
            WHERE relnamespace = 'public'::regnamespace
              AND relname IN ('mtg_rulesets', 'mtg_rule_entries')
            """,
            Cancellation);

    private async Task<(string Version, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, stamped_at FROM grimoire_platform.shape_versions WHERE shape = 'rules'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        if (!await reader.ReadAsync(Cancellation))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetDateTime(1));
    }

    private async Task<string?> MismatchAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await RulesShape.MismatchAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);
    }

    private async Task<IReadOnlyCollection<string>> ProjectRulesAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await SchemaProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            RulesShape.QualifiedTableNames,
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
