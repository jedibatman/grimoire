using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Decks.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.Infrastructure.Persistence.Schema;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Analytics.Persistence.AnalyticsPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Analytics.Persistence;

/// <summary>
/// The <c>migrate</c> analytics shape step and its grants and facts, through the production
/// <c>migrate</c> against a real PostgreSQL 16 server: create, exact verify with rows, every
/// refusal by object class and by ownership, the step order, the shape events
/// <c>2000</c>–<c>2003</c>, and the web role's least privileges on the three tables.
/// </summary>
[Collection(AnalyticsPersistencePostgreSqlTestGroup.Name)]
public sealed class AnalyticsShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string DropAllTables =
        "DROP TABLE public.collection_value_snapshot_positions, public.collection_value_snapshots, public.product_events;";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create and verify.

    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeAndIsStamped()
    {
        await fixture.ResetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal("v1", AnalyticsShape.ManifestVersion);
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            AnalyticsShape.Manifest.Lines.Order(StringComparer.Ordinal),
            (await ProjectAnalyticsAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(Enumerable.Repeat(PostgreSqlFixture.MigratorRole, 3), await OwnersAsync());

        var created = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2000);
        Assert.Equal(
            ("AnalyticsShapeCreated", "lifecycle", "migrate", "created", "v1"),
            (created.EventId.Name, created.Properties["traceId"] as string, created.Properties["route"] as string,
                created.Properties["outcome"] as string, created.Properties["manifestVersion"] as string));
        Assert.IsType<double>(created.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2001 or 2002 or 2003);
        AssertNoCredentials(fixture, created);
    }

    /// <summary>
    /// The manifest declares the three tables, both <c>users</c> cascades and the snapshot
    /// cascade, no catalog reference, the two unique indexes, and every named index the
    /// import map relies on.
    /// </summary>
    [Fact]
    public void TheManifestDeclaresTheCascadesAndNamedIndexes()
    {
        var shape = AnalyticsShape.Manifest.Shape;
        Assert.Equal(
            ["public.collection_value_snapshot_positions", "public.collection_value_snapshots", "public.product_events"],
            shape.QualifiedTableNames);
        Assert.Empty(shape.Extensions);
        Assert.Empty(shape.Triggers);
        Assert.Empty(shape.Rules);
        Assert.Empty(shape.Policies);

        Assert.Equal(
            [
                "collection_value_snapshot_positions.snapshot_id->collection_value_snapshots:c",
                "collection_value_snapshots.user_id->users:c",
                "product_events.user_id->users:c"
            ],
            shape.Constraints
                .Where(static constraint => constraint.Type == "f")
                .Select(static constraint =>
                    $"{constraint.Table}.{string.Join(",", constraint.Columns)}->{constraint.ReferencedTable}:{constraint.OnDelete}")
                .Order(StringComparer.Ordinal));
        Assert.Equal(
            ["collection_value_snapshot_positions_pkey", "collection_value_snapshots_pkey", "product_events_pkey"],
            shape.Constraints.Where(static constraint => constraint.Type == "p").Select(static constraint => constraint.Name));
        Assert.Equal(6, shape.Constraints.Count);

        Assert.Equal(
            [
                "collection_value_snapshot_positions.collection_value_snapshot_positions_pkey:unique(id)",
                "collection_value_snapshot_positions.collection_value_snapshot_positions_snapshot_id_index:(snapshot_id)",
                "collection_value_snapshot_positions.collection_value_snapshot_positions_snapshot_id_position_key_in:unique(snapshot_id,position_key)",
                "collection_value_snapshots.collection_value_snapshots_pkey:unique(id)",
                "collection_value_snapshots.collection_value_snapshots_snapshot_date_index:(snapshot_date)",
                "collection_value_snapshots.collection_value_snapshots_user_id_snapshot_date_index:unique(user_id,snapshot_date)",
                "product_events.product_events_event_name_index:(event_name)",
                "product_events.product_events_inserted_at_index:(inserted_at)",
                "product_events.product_events_pkey:unique(id)",
                "product_events.product_events_surface_index:(surface)",
                "product_events.product_events_user_id_index:(user_id)",
                "product_events.product_events_user_id_inserted_at_index:(user_id,inserted_at)"
            ],
            shape.Indexes
                .Select(static index =>
                    $"{index.Table}.{index.Name}:{(index.Unique ? "unique" : "")}({string.Join(",", index.Keys)})")
                .Order(StringComparer.Ordinal));
        Assert.All(shape.Indexes, static index => Assert.Null(index.Predicate));

        var columns = shape.Columns.ToDictionary(static column => $"{column.Table}.{column.Name}", StringComparer.Ordinal);
        Assert.Equal(37, columns.Count);
        Assert.Equal(
            ("numeric", -1, true, "0"),
            Describe(columns["collection_value_snapshots.total_value_usd"]));
        Assert.Equal(
            ("varchar", 259, true, "'system'::character varying"),
            Describe(columns["collection_value_snapshots.capture_source"]));
        Assert.Equal(
            ("varchar", 259, true, "'unknown'::character varying"),
            Describe(columns["product_events.device_class"]));
        Assert.Equal(("jsonb", -1, true, "'{}'::jsonb"), Describe(columns["product_events.metadata"]));
        Assert.Equal(("uuid", -1, false, null), Describe(columns["collection_value_snapshot_positions.catalog_print_id"]));
        Assert.Equal(("numeric", -1, false, null), Describe(columns["collection_value_snapshot_positions.unit_price_usd"]));
        Assert.Equal(("timestamp", 0, true, null), Describe(columns["product_events.inserted_at"]));
        Assert.DoesNotContain("product_events.updated_at", columns.Keys);
        Assert.DoesNotContain("collection_value_snapshot_positions.updated_at", columns.Keys);

        static (string, int, bool, string?) Describe(ColumnShape column) =>
            (column.TypeName, column.TypeModifier, column.NotNull, column.Default);
    }

    /// <summary>
    /// A second run on a database whose three tables hold rows verifies them without DDL,
    /// keeps every row, leaves the <c>analytics</c> row and its stamp as they were, and logs
    /// <c>2001</c>.
    /// </summary>
    [Fact]
    public async Task ASecondRunVerifiesTheShapeAndKeepsEveryRow()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertAnalyticsRowsAsync(fixture, Cancellation);
        var rows = await AnalyticsRowDigestAsync(fixture, Cancellation);
        var row = await ReadShapeRowAsync();
        var shape = await ProjectAnalyticsAsync();
        using var logs = new TestLogCollectorProvider();

        await MigrateAsync(fixture, Cancellation, logs);

        Assert.Equal(rows, await AnalyticsRowDigestAsync(fixture, Cancellation));
        Assert.Equal(row, await ReadShapeRowAsync());
        Assert.Equal(shape.Order(StringComparer.Ordinal), (await ProjectAnalyticsAsync()).Order(StringComparer.Ordinal));
        Assert.Equal(1L, await CountAsync("collection_value_snapshots"));
        Assert.Equal(2L, await CountAsync("collection_value_snapshot_positions"));
        Assert.Equal(1L, await CountAsync("product_events"));
        var verified = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2001);
        Assert.Equal(
            ("AnalyticsShapeVerified", "verified", "v1"),
            (verified.EventId.Name, verified.Properties["outcome"] as string, verified.Properties["manifestVersion"] as string));
        Assert.IsType<double>(verified.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2000 or 2002 or 2003);
        AssertNoRowData(logs);
    }

    /// <summary>A missing or different <c>analytics</c> row on verified tables is stamped v1 again.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("v0")]
    public async Task AMissingOrDifferentRowOnVerifiedTablesIsRestamped(string? version)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await SetAnalyticsRowAsync(fixture, version, Cancellation);

        await MigrateAsync(fixture, Cancellation);

        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
    }

    /// <summary>Deleting a user removes that user's snapshots, their positions, and the user's events.</summary>
    [Fact]
    public async Task DeletingAUserCascadesToItsAnalyticsRows()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertAnalyticsRowsAsync(fixture, Cancellation);

        await fixture.ExecuteMigratorAsync($"DELETE FROM public.users WHERE id = '{Owner}';", Cancellation);

        Assert.Equal(0L, await CountAsync("collection_value_snapshots"));
        Assert.Equal(0L, await CountAsync("collection_value_snapshot_positions"));
        Assert.Equal(0L, await CountAsync("product_events"));
    }

    // Refusals.

    public static TheoryData<string> PartialSets() => new()
    {
        "DROP TABLE public.collection_value_snapshot_positions, public.collection_value_snapshots;",
        "DROP TABLE public.collection_value_snapshot_positions;",
        "DROP TABLE public.product_events;"
    };

    /// <summary>
    /// Some but not all of the three tables is refused as <c>table</c> before grants, changes
    /// nothing, and is diagnosed by one <c>2002</c> event. The first case leaves only
    /// <c>product_events</c>.
    /// </summary>
    [Theory]
    [MemberData(nameof(PartialSets))]
    public async Task APartialTableSetIsRefusedWithoutChanges(string dropSql)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(dropSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(AnalyticsShapeStep.ShapeMismatchReason, "table");
    }

    public static TheoryData<string, string> Mismatches() => new()
    {
        { "DROP INDEX public.collection_value_snapshot_positions_snapshot_id_position_key_in;", "index" },
        {
            """
            DROP INDEX public.collection_value_snapshots_user_id_snapshot_date_index;
            CREATE INDEX collection_value_snapshots_user_id_snapshot_date_index
                ON public.collection_value_snapshots (user_id, snapshot_date);
            """,
            "index"
        },
        { "CREATE INDEX product_events_extra_index ON public.product_events (device_class);", "index" },
        { "ALTER TABLE public.collection_value_snapshots DROP CONSTRAINT collection_value_snapshots_user_id_fkey;", "constraint" },
        {
            """
            ALTER TABLE public.product_events DROP CONSTRAINT product_events_user_id_fkey;
            ALTER TABLE public.product_events ADD CONSTRAINT product_events_user_id_fkey
                FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE RESTRICT;
            """,
            "constraint"
        },
        {
            """
            ALTER TABLE public.collection_value_snapshot_positions ADD CONSTRAINT collection_value_snapshot_positions_catalog_print_id_fkey
                FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE SET NULL NOT VALID;
            """,
            "constraint"
        },
        { "ALTER TABLE public.collection_value_snapshot_positions ADD CONSTRAINT copy_count_positive CHECK (copy_count > 0);", "constraint" },
        { "ALTER TABLE public.product_events ADD COLUMN updated_at timestamp(0) without time zone;", "column" },
        { "ALTER TABLE public.product_events ALTER COLUMN device_class DROP DEFAULT;", "column" },
        { "ALTER TABLE public.product_events ALTER COLUMN metadata TYPE json;", "column" },
        { "ALTER TABLE public.collection_value_snapshots ALTER COLUMN total_value_usd TYPE numeric(12,2);", "column" },
        { "ALTER TABLE public.collection_value_snapshot_positions ALTER COLUMN position_key DROP NOT NULL;", "column" },
        { "ALTER TABLE public.collection_value_snapshot_positions ENABLE ROW LEVEL SECURITY;", "table" },
        {
            """
            CREATE FUNCTION public.analytics_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER analytics_extra BEFORE INSERT ON public.product_events
                FOR EACH ROW EXECUTE FUNCTION public.analytics_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE snapshots_extra AS ON DELETE TO public.collection_value_snapshots DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY events_extra ON public.product_events USING (true);", "policy" }
    };

    /// <summary>
    /// Each difference from v1 is refused with its object class, changes nothing, and is
    /// diagnosed by one <c>2002</c> event that carries no row data or connection detail.
    /// </summary>
    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertAnalyticsRowsAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(tamperSql, Cancellation);
        await AssertRefusedWithoutChangesAsync(AnalyticsShapeStep.ShapeMismatchReason, objectClass);
    }

    /// <summary>An analytics table the migration role does not own is refused as ownership in preflight, by event <c>2003</c>.</summary>
    [Theory]
    [InlineData("collection_value_snapshots")]
    [InlineData("collection_value_snapshot_positions")]
    [InlineData("product_events")]
    public async Task ATableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership(string table)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync($"ALTER TABLE public.{table} OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync(logs => MigrateAsync(fixture, Cancellation, logs));
    }

    /// <summary>
    /// With a partial set, a table the migration role does not own is still refused as
    /// ownership, before the partial set is.
    /// </summary>
    [Fact]
    public async Task OwnershipIsCheckedBeforeThePartialSet()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync("DROP TABLE public.collection_value_snapshot_positions;", Cancellation);
        await fixture.ExecuteAdminAsync("ALTER TABLE public.product_events OWNER TO CURRENT_USER;", Cancellation);
        await AssertOwnershipRefusedAsync(logs => MigrateAsync(fixture, Cancellation, logs));
    }

    /// <summary>
    /// Before a create, a <c>users</c> the migration role neither owns nor may reference is
    /// refused as ownership in preflight, before any change. The deck step checks
    /// <c>users</c> on every run and runs first, so this run leaves it out to reach the
    /// analytics check.
    /// </summary>
    [Fact]
    public async Task AnUnreferenceableUsersTableIsRefusedAsOwnershipBeforeACreate()
    {
        await MigrateWithoutAnalyticsTablesAsync();
        await fixture.ExecuteAdminAsync(
            $"ALTER TABLE public.users OWNER TO CURRENT_USER; REVOKE REFERENCES ON TABLE public.users FROM {PostgreSqlFixture.MigratorRole};",
            Cancellation);
        await AssertOwnershipRefusedAsync(logs => MigrateWithoutDeckStepAsync(fixture, Cancellation, logs));
    }

    /// <summary>
    /// On a verify, <c>users</c> is not checked: the existing foreign keys need nothing more
    /// from it, so only the analytics tables' own ownership decides.
    /// </summary>
    [Fact]
    public async Task AnUnreferenceableUsersTableDoesNotRefuseAVerify()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(
            $"ALTER TABLE public.users OWNER TO CURRENT_USER; REVOKE REFERENCES ON TABLE public.users FROM {PostgreSqlFixture.MigratorRole};",
            Cancellation);
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
        await connection.OpenAsync(Cancellation);

        var action = await AnalyticsShapeStep.PlanAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);

        Assert.Equal(AnalyticsShapeAction.Verify, action);
    }

    /// <summary>
    /// <c>REFERENCES</c> alone on a <c>users</c> another role owns is enough for the create:
    /// the real <c>migrate</c> creates the v1 shape, foreign keys included, stamps the
    /// <c>analytics</c> row, and logs <c>2000</c>. The deck step is left out because it
    /// checks <c>users</c> on every run and runs first.
    /// </summary>
    [Fact]
    public async Task AReferenceableUsersTableAnotherRoleOwnsAllowsTheCreate()
    {
        await MigrateWithoutAnalyticsTablesAsync();
        await fixture.ExecuteAdminAsync(
            $"""
            ALTER TABLE public.users OWNER TO CURRENT_USER;
            REVOKE ALL ON TABLE public.users FROM {PostgreSqlFixture.MigratorRole};
            GRANT REFERENCES ON TABLE public.users TO {PostgreSqlFixture.MigratorRole};
            """,
            Cancellation);
        Assert.Equal(
            "SELECT=False,INSERT=False,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=True,TRIGGER=False",
            await fixture.ScalarAdminAsync<string>(
                $"""
                SELECT string_agg(privilege || '=' || initcap(has_table_privilege('{PostgreSqlFixture.MigratorRole}', 'public.users', privilege)::text), ',' ORDER BY ordinal)
                FROM unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) WITH ORDINALITY AS p (privilege, ordinal)
                """,
                Cancellation));
        using var logs = new TestLogCollectorProvider();

        await MigrateWithoutDeckStepAsync(fixture, Cancellation, logs);

        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2002 or 2003);
        Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2000);
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            AnalyticsShape.Manifest.Lines.Order(StringComparer.Ordinal),
            (await ProjectAnalyticsAsync()).Order(StringComparer.Ordinal));
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        Assert.Equal(Enumerable.Repeat(PostgreSqlFixture.MigratorRole, 3), await OwnersAsync());
    }

    /// <summary>Another relation or type already holding a name the create would add is refused before any change.</summary>
    [Theory]
    [InlineData("CREATE SEQUENCE public.product_events_surface_index;", AnalyticsShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE SEQUENCE public.collection_value_snapshots_pkey;", AnalyticsShapeStep.NameCollisionObjectClass)]
    [InlineData(
        "CREATE SEQUENCE public.collection_value_snapshot_positions_snapshot_id_position_key_in;",
        AnalyticsShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE TYPE public.product_events AS ENUM ('event');", AnalyticsShapeStep.TypeCollisionObjectClass)]
    [InlineData("CREATE DOMAIN public.collection_value_snapshots AS text;", AnalyticsShapeStep.TypeCollisionObjectClass)]
    public async Task ANameTheCreateWouldAddIsRefusedBeforeAnyChange(string sql, string objectClass)
    {
        await MigrateWithoutAnalyticsTablesAsync();
        await fixture.ExecuteMigratorAsync(sql, Cancellation);
        await AssertRefusedWithoutChangesAsync(AnalyticsShapeStep.NameCollisionReason, objectClass);
    }

    // Order.

    /// <summary>
    /// The analytics step runs at 850, after the collection step at 750 and the deck step at
    /// 800, and owns the three tables in the fact check.
    /// </summary>
    [Fact]
    public async Task TheAnalyticsStepRunsAfterTheCollectionAndDeckSteps()
    {
        await using var services = CreateServices(fixture, RuntimeMode.Migrate);
        var steps = services.GetServices<IMigrationStep>().OrderBy(static step => step.Order).ToList();

        var analytics = Assert.Single(steps, static step => step is AnalyticsShapeStep);
        var index = steps.IndexOf(analytics);
        Assert.Equal(850, MigrationStepOrder.AnalyticsShape);
        Assert.Equal(MigrationStepOrder.AnalyticsShape, analytics.Order);
        Assert.True(MigrationStepOrder.CollectionShape < MigrationStepOrder.DeckShape);
        Assert.True(MigrationStepOrder.DeckShape < MigrationStepOrder.AnalyticsShape);
        Assert.IsType<DeckShapeStep>(steps[index - 1]);
        Assert.Contains(steps.Take(index), static step => step is CollectionShapeStep);
        Assert.All(steps.Take(index), static step => Assert.True(step.Order < MigrationStepOrder.AnalyticsShape));
        Assert.All(steps.Skip(index + 1), static step => Assert.True(step.Order > MigrationStepOrder.AnalyticsShape));
        Assert.Equal(
            ["collection_value_snapshot_positions", "collection_value_snapshots", "product_events"],
            services.GetServices<OwnedTable>()
                .Where(static table => AnalyticsShape.QualifiedTableNames.Contains(table.QualifiedName))
                .Select(static table => table.Name)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));
    }

    /// <summary>Registering the analytics persistence twice adds one step, one context, and one gate.</summary>
    [Fact]
    public async Task RegisteringTwiceChangesNothing()
    {
        var services = new ServiceCollection();
        services.AddAnalyticsPersistence();
        var count = services.Count;

        services.AddAnalyticsPersistence();

        Assert.Equal(count, services.Count);
        Assert.Single(services, static descriptor => descriptor.ImplementationType == typeof(AnalyticsShapeStep));
        Assert.Single(services, static descriptor => descriptor.ServiceType == typeof(IAnalyticsStateProbe));
        await using var provider = CreateServices(fixture, RuntimeMode.Migrate);
        Assert.Single(provider.GetServices<IMigrationStep>(), static step => step is AnalyticsShapeStep);
    }

    // Grants and facts.

    /// <summary>
    /// The web role holds exactly its least privileges on the three tables, can use them, and
    /// can truncate, alter, or restamp none of them.
    /// </summary>
    [Fact]
    public async Task TheWebRoleHoldsLeastPrivilegeOnTheThreeTables()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await InsertAnalyticsRowsAsync(fixture, Cancellation);

        Assert.Equal(
            "SELECT=True,INSERT=True,UPDATE=True,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
            await PrivilegesAsync(fixture, AnalyticsShape.Snapshots, Cancellation));
        Assert.Equal(
            "SELECT=True,INSERT=True,UPDATE=False,DELETE=True,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
            await PrivilegesAsync(fixture, AnalyticsShape.SnapshotPositions, Cancellation));
        Assert.Equal(
            "SELECT=True,INSERT=True,UPDATE=False,DELETE=False,TRUNCATE=False,REFERENCES=False,TRIGGER=False",
            await PrivilegesAsync(fixture, AnalyticsShape.ProductEvents, Cancellation));
        Assert.Empty(await ViolationsAsync(fixture, Facts(), Cancellation));

        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            $"""
            SELECT count(*) FROM public.collection_value_snapshots;
            UPDATE public.collection_value_snapshots SET updated_at = updated_at WHERE id = '{Snapshot}';
            DELETE FROM public.collection_value_snapshot_positions WHERE false;
            INSERT INTO public.product_events (id, event_name, surface, user_id, inserted_at)
            VALUES ('a4000000-0000-4000-8000-000000000002', 'value_surface_engaged', 'collection_index', '{Owner}', now());
            """);
        foreach (var sql in new[]
                 {
                     "DELETE FROM public.collection_value_snapshots WHERE false",
                     "UPDATE public.collection_value_snapshot_positions SET copy_count = copy_count WHERE false",
                     "UPDATE public.product_events SET surface = surface WHERE false",
                     "DELETE FROM public.product_events WHERE false",
                     "TRUNCATE public.product_events",
                     "ALTER TABLE public.collection_value_snapshots ADD COLUMN extra text",
                     "CREATE INDEX web_events_index ON public.product_events (surface)",
                     "UPDATE grimoire_platform.shape_versions SET manifest_version = 'v0' WHERE shape = 'analytics'"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(denied.SqlState is PostgresErrorCodes.InsufficientPrivilege, $"{sql}: {denied.SqlState}");
        }
    }

    public static TheoryData<string, string> ForbiddenPrivileges() => new()
    {
        { "GRANT DELETE ON TABLE public.collection_value_snapshots TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "DELETE") },
        { "GRANT TRUNCATE ON TABLE public.collection_value_snapshots TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "TRUNCATE") },
        { "GRANT REFERENCES ON TABLE public.collection_value_snapshots TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "REFERENCES") },
        { "GRANT REFERENCES (id) ON TABLE public.collection_value_snapshots TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "REFERENCES") },
        { "GRANT TRIGGER ON TABLE public.collection_value_snapshots TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.Snapshots, "TRIGGER") },
        { "GRANT UPDATE ON TABLE public.collection_value_snapshot_positions TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.SnapshotPositions, "UPDATE") },
        { "GRANT UPDATE (copy_count) ON TABLE public.collection_value_snapshot_positions TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.SnapshotPositions, "UPDATE") },
        { "GRANT TRUNCATE ON TABLE public.collection_value_snapshot_positions TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.SnapshotPositions, "TRUNCATE") },
        { "GRANT REFERENCES ON TABLE public.collection_value_snapshot_positions TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.SnapshotPositions, "REFERENCES") },
        { "GRANT TRIGGER ON TABLE public.collection_value_snapshot_positions TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.SnapshotPositions, "TRIGGER") },
        { "GRANT UPDATE ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "UPDATE") },
        { "GRANT UPDATE (metadata) ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "UPDATE") },
        { "GRANT DELETE ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "DELETE") },
        { "GRANT TRUNCATE ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "TRUNCATE") },
        { "GRANT REFERENCES (user_id) ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "REFERENCES") },
        { "GRANT TRIGGER ON TABLE public.product_events TO PUBLIC;", AnalyticsShapeStep.HoldsViolation(AnalyticsShape.ProductEvents, "TRIGGER") }
    };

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
    /// A missing grant on each table and web-role ownership of each table are fact
    /// violations, and the next <c>migrate</c> restores the grants.
    /// </summary>
    [Fact]
    public async Task AMissingOrOwnedPrivilegeIsAFactViolation()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(
            $"""
            REVOKE UPDATE ON TABLE public.collection_value_snapshots FROM {PostgreSqlFixture.WebRole};
            REVOKE DELETE ON TABLE public.collection_value_snapshot_positions FROM {PostgreSqlFixture.WebRole};
            REVOKE INSERT ON TABLE public.product_events FROM {PostgreSqlFixture.WebRole};
            """,
            Cancellation);

        Assert.Equal(
            [
                AnalyticsShapeStep.LacksViolation(AnalyticsShape.Snapshots),
                AnalyticsShapeStep.LacksViolation(AnalyticsShape.SnapshotPositions),
                AnalyticsShapeStep.LacksViolation(AnalyticsShape.ProductEvents)
            ],
            await ViolationsAsync(fixture, Facts(), Cancellation));

        await MigrateAsync(fixture, Cancellation);
        Assert.Empty(await ViolationsAsync(fixture, Facts(), Cancellation));

        await fixture.ExecuteAdminAsync(
            string.Concat(AnalyticsShape.QualifiedTableNames.Select(static table =>
                $"ALTER TABLE {table} OWNER TO {PostgreSqlFixture.WebRole};")),
            Cancellation);
        var owned = await ViolationsAsync(fixture, Facts(), Cancellation);
        Assert.All(AnalyticsShape.QualifiedTableNames, table => Assert.Contains(AnalyticsShapeStep.OwnsViolation(table), owned));
    }

    private static IReadOnlyList<PrivilegeFact> Facts() =>
        new AnalyticsShapeStep(NullLogger<AnalyticsShapeStep>.Instance).PrivilegeFacts;

    private async Task AssertRefusedWithoutChangesAsync(string reason, string objectClass)
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => MigrateAsync(fixture, Cancellation, logs));

        Assert.Equal((reason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2002);
        Assert.Equal(
            ("AnalyticsShapeRefused", "lifecycle", "migrate", "refused", reason, objectClass, "v1"),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"] as string));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2000 or 2001 or 2003);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
        AssertNoRowData(logs);
    }

    private async Task AssertOwnershipRefusedAsync(Func<TestLogCollectorProvider, Task> migrate)
    {
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => migrate(logs));

        Assert.Equal(
            (AnalyticsShapeStep.OwnershipReason, AnalyticsShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2003);
        Assert.Equal(
            ("AnalyticsShapeOwnershipRefused", "lifecycle", "migrate", "refused", AnalyticsShapeStep.OwnershipReason, "v1"),
            (diagnosed.EventId.Name, diagnosed.Properties["traceId"] as string, diagnosed.Properties["route"] as string,
                diagnosed.Properties["outcome"] as string, diagnosed.Properties["reason"] as string,
                diagnosed.Properties["manifestVersion"] as string));
        Assert.IsType<double>(diagnosed.Properties["elapsedMs"]);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is 2000 or 2001 or 2002);
        Assert.All(logs.Entries, entry => AssertNoCredentials(fixture, entry));
    }

    /// <summary>A migrated database without the three analytics tables or their shape row, so the next run creates them.</summary>
    private async Task MigrateWithoutAnalyticsTablesAsync()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(DropAllTables, Cancellation);
        await SetAnalyticsRowAsync(fixture, null, Cancellation);
    }

    private Task<long> CountAsync(string table) =>
        fixture.ScalarAdminAsync<long>($"SELECT count(*) FROM public.{table}", Cancellation);

    private Task<string[]> OwnersAsync() =>
        fixture.ScalarAdminAsync<string[]>(
            """
            SELECT array_agg(pg_catalog.pg_get_userbyid(relowner)::text ORDER BY relname)
            FROM pg_catalog.pg_class
            WHERE relnamespace = 'public'::regnamespace
              AND relname IN ('collection_value_snapshots', 'collection_value_snapshot_positions', 'product_events')
            """,
            Cancellation);

    private async Task<(string Version, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, stamped_at FROM grimoire_platform.shape_versions WHERE shape = 'analytics'",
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
        return await AnalyticsShape.MismatchAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);
    }

    private async Task<IReadOnlyCollection<string>> ProjectAnalyticsAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await SchemaProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            AnalyticsShape.QualifiedTableNames,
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
