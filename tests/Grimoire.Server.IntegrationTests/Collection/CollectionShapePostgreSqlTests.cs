using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Collection;

/// <summary>
/// The collection shape's own PostgreSQL collection: one fixture container shared by the
/// shape step tests, each of which resets the target database first.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CollectionShapePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "collection-shape-postgresql";
}

/// <summary>
/// The <c>migrate</c> collection shape step and its grants and facts (migrate-collection
/// task 2.2, design Decision 2), through the production <c>migrate</c> against a real
/// PostgreSQL 16 server: create on a clean database, verify of the database Phoenix's own
/// migrations built (the pinned <c>phoenix-migrated.schema.sql</c>), every refusal by
/// object class and by ownership, the collection state the gate derives from the shape
/// rows, and the web role's privileges on <c>cards</c>.
/// </summary>
[Collection(CollectionShapePostgreSqlTestGroup.Name)]
public sealed class CollectionShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CollectionFact = "it can truncate, reference, or add a trigger to the collection table";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create.

    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeStampedCreated()
    {
        await fixture.ResetAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal("v1", CollectionShape.ManifestVersion);
        Assert.Equal(("v1", CollectionShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
        Assert.Null(await MismatchAsync());
        Assert.Equal(
            PostgreSqlFixture.TargetMigrator,
            await fixture.ScalarTargetAdminAsync<string>(
                "SELECT pg_catalog.pg_get_userbyid(relowner)::text FROM pg_catalog.pg_class WHERE oid = 'public.cards'::regclass",
                Cancellation));
    }

    /// <summary>A verify run that finds the current row changes nothing, the stamp included.</summary>
    [Fact]
    public async Task VerifyOfTheCurrentShapeWritesNothing()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        var before = await ReadShapeRowAsync();
        var shapeBefore = await DumpCollectionAsync();
        using var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(Cancellation, logs: logs);

        Assert.Equal(before, await ReadShapeRowAsync());
        Assert.Equal(shapeBefore, await DumpCollectionAsync());
        Assert.Contains(logs.Entries, static entry => entry.EventId.Id == 1701);
    }

    [Fact]
    public async Task AdoptedIdentityOnlyDatabaseGetsTheShapeStampedCreated()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)), logs);

        Assert.Equal(("v1", CollectionShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
        Assert.Null(await MismatchAsync());
        Assert.Contains(logs.Entries, static entry => entry.EventId.Id == 1700);
    }

    // Verify.

    /// <summary>
    /// The manifest is the capture: the projection of the database Phoenix's own migrations
    /// built is exactly the manifest's lines.
    /// </summary>
    [Fact]
    public async Task TheManifestIsExactlyThePhoenixMigratedShape()
    {
        await LoadPhoenixMigratedAsync();

        var observed = await ProjectCollectionAsync();

        Assert.Equal(
            CollectionShape.Manifest.Lines.Order(StringComparer.Ordinal),
            observed.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An adoption run on the Phoenix-migrated database verifies <c>cards</c> exactly,
    /// keeps its rows, and stamps origin <c>adopted</c>; a later run writes nothing.
    /// </summary>
    [Fact]
    public async Task PhoenixMigratedDatabaseIsVerifiedAndStampedAdopted()
    {
        await LoadPhoenixMigratedAsync();
        var shapeBefore = await DumpCollectionAsync();

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));
        var row = await ReadShapeRowAsync();
        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(("v1", CollectionShapeStep.OriginAdopted), ShapeRow(row));
        Assert.Equal(row, await ReadShapeRowAsync());
        Assert.Equal(shapeBefore, await DumpCollectionAsync());
    }

    /// <summary>
    /// A missing <c>collection</c> row on a verified database is restamped
    /// <c>adopted</c>, because the step did not create the table it verified.
    /// </summary>
    [Fact]
    public async Task AMissingRowOnAVerifiedTableIsStampedAdopted()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(
            "DELETE FROM grimoire_platform.target_shape_versions WHERE shape = 'collection';",
            Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(("v1", CollectionShapeStep.OriginAdopted), ShapeRow(await ReadShapeRowAsync()));
    }

    // Refusals.

    public static TheoryData<string, string> Mismatches() => new()
    {
        {
            """
            ALTER TABLE public.cards DROP CONSTRAINT cards_catalog_print_id_fkey;
            ALTER TABLE public.cards ADD CONSTRAINT cards_catalog_print_id_fkey
                FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE CASCADE;
            """,
            "constraint"
        },
        { "ALTER TABLE public.cards DROP CONSTRAINT cards_catalog_print_id_fkey;", "constraint" },
        { "ALTER TABLE public.cards RENAME CONSTRAINT cards_user_id_fkey TO items_user_id_fkey;", "constraint" },
        { "ALTER TABLE public.cards RENAME CONSTRAINT cards_pkey TO items_pkey;", "index" },
        { "ALTER TABLE public.cards ADD CONSTRAINT cards_quantity_check CHECK (quantity > 0);", "constraint" },
        { "ALTER TABLE public.cards ENABLE ROW LEVEL SECURITY;", "table" },
        { "ALTER TABLE public.cards ADD COLUMN extra text;", "column" },
        { "ALTER TABLE public.cards ALTER COLUMN finish DROP DEFAULT;", "column" },
        { "ALTER TABLE public.cards ALTER COLUMN notes TYPE text;", "column" },
        { "CREATE INDEX cards_extra_index ON public.cards (name);", "index" },
        { "DROP INDEX public.cards_user_id_name_index;", "index" },
        {
            """
            CREATE FUNCTION public.cards_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER cards_extra BEFORE INSERT ON public.cards FOR EACH ROW EXECUTE FUNCTION public.cards_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE cards_extra AS ON DELETE TO public.cards DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY cards_extra ON public.cards USING (true);", "policy" }
    };

    /// <summary>
    /// Each difference from v1 is refused with its object class, changes nothing, and is
    /// diagnosed by one <c>1702</c> event that carries no row data or connection detail.
    /// </summary>
    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(tamperSql, Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal((CollectionShapeStep.ShapeMismatchReason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1702);
        Assert.Equal(
            ("CollectionShapeRefused", CollectionShapeStep.ShapeMismatchReason, objectClass, "v1"),
            (diagnosed.EventId.Name, diagnosed.Properties["reason"] as string, diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"] as string));
        var connection = new NpgsqlConnectionStringBuilder(fixture.TargetMigratorConnectionString);
        string[] forbidden = [connection.Password!, "Host=", "Password=", connection.Host + ":" + connection.Port];
        Assert.All(logs.Entries, entry => Assert.All(forbidden, text => Assert.DoesNotContain(text, entry.SearchableText, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// On an adoption run every collection refusal comes from the read-only preflight, so
    /// the identity step never stamps the marker and nothing changes.
    /// </summary>
    [Theory]
    [InlineData("ALTER TABLE public.cards ADD COLUMN extra text;", false, CollectionShapeStep.ShapeMismatchReason, "column")]
    [InlineData("ALTER TABLE public.cards DROP CONSTRAINT cards_catalog_print_id_fkey; ALTER TABLE public.cards ADD CONSTRAINT cards_catalog_print_id_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE RESTRICT;", false, CollectionShapeStep.ShapeMismatchReason, "constraint")]
    [InlineData("ALTER TABLE public.cards OWNER TO CURRENT_USER;", true, CollectionShapeStep.OwnershipReason, CollectionShapeStep.OwnershipObjectClass)]
    public async Task AnAdoptionRunRefusesEveryCollectionProblemBeforeTheMarkerStamp(
        string tamperSql,
        bool asAdministrator,
        string reason,
        string objectClass)
    {
        await LoadPhoenixMigratedAsync();
        if (asAdministrator)
        {
            await fixture.ExecuteTargetAdminAsync(tamperSql, Cancellation);
        }
        else
        {
            await fixture.ExecuteTargetMigratorAsync(tamperSql, Cancellation);
        }

        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.Equal((reason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(0L, await CountPlatformSchemasAsync());
    }

    /// <summary>A <c>cards</c> the migration role does not own is refused as ownership, by event <c>1703</c>.</summary>
    [Fact]
    public async Task ACardsTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync("ALTER TABLE public.cards OWNER TO CURRENT_USER;", Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal(
            (CollectionShapeStep.OwnershipReason, CollectionShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1703);
        Assert.Equal(CollectionShapeStep.OwnershipReason, diagnosed.Properties["reason"] as string);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1702);
    }

    /// <summary>
    /// Before a create, an adopted <c>users</c> the migration role neither owns nor may
    /// reference is refused as ownership in preflight, before the marker stamp.
    /// </summary>
    [Fact]
    public async Task AnUnreferenceableUsersTableIsRefusedAsOwnershipBeforeACreate()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(
            $"ALTER TABLE public.users OWNER TO CURRENT_USER; REVOKE REFERENCES ON TABLE public.users FROM {PostgreSqlFixture.TargetMigrator};",
            Cancellation);
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity), logs));

        Assert.Equal(
            (CollectionShapeStep.OwnershipReason, CollectionShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(0L, await CountPlatformSchemasAsync());
        Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1703);
    }

    /// <summary>
    /// Before a create, a <c>catalog_prints</c> the migration role neither owns nor may
    /// reference is refused before any change. The catalog step's own ownership preflight
    /// runs first and refuses it, so the collection preflight's <c>catalog_prints</c> check
    /// is a backstop that this order never reaches.
    /// </summary>
    [Fact]
    public async Task AnUnreferenceableCatalogPrintsTableIsRefusedBeforeACreate()
    {
        await LoadPhoenixMigratedAsync();
        await fixture.ExecuteTargetMigratorAsync("DROP TABLE public.cards;", Cancellation);
        await fixture.ExecuteTargetAdminAsync("ALTER TABLE public.catalog_prints OWNER TO CURRENT_USER;", Cancellation);
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.Equal(CatalogShapeStep.OwnershipReason, refusal.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(0L, await CountPlatformSchemasAsync());
    }

    /// <summary>
    /// <c>REFERENCES</c> on an adopted <c>users</c> another role owns is enough for the
    /// create: the foreign key needs nothing more.
    /// </summary>
    [Fact]
    public async Task AReferenceableUsersTableAnotherRoleOwnsAllowsTheCreate()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(
            $"""
            ALTER TABLE public.users OWNER TO CURRENT_USER;
            GRANT SELECT, INSERT, UPDATE, DELETE, REFERENCES ON TABLE public.users TO {PostgreSqlFixture.TargetMigrator} WITH GRANT OPTION;
            """,
            Cancellation);
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);

        // Only the collection preflight is under test: a later step may still refuse a
        // users table it does not own, but never as a collection refusal.
        var failure = await Record.ExceptionAsync(() => fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.False(
            failure is TargetDatabaseRefusedException { Reason: CollectionShapeStep.OwnershipReason },
            failure?.ToString());
        if (failure is null)
        {
            Assert.Equal(("v1", CollectionShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
        }
    }

    /// <summary>Another relation already holding a name the create would add is refused before any change.</summary>
    [Theory]
    [InlineData("CREATE SEQUENCE public.cards_user_id_name_index;", CollectionShapeStep.NameCollisionObjectClass)]
    [InlineData("CREATE TYPE public.cards AS ENUM ('card');", CollectionShapeStep.TypeCollisionObjectClass)]
    [InlineData("CREATE DOMAIN public.cards AS text;", CollectionShapeStep.TypeCollisionObjectClass)]
    public async Task ANameTheCreateWouldAddIsRefusedBeforeAnyChange(string sql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(sql, Cancellation);
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.Equal((CollectionShapeStep.NameCollisionReason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(0L, await CountPlatformSchemasAsync());
    }

    /// <summary>
    /// <c>cards</c> is a registered adopted table: on an unmarked database it is refused by
    /// the guard before platform migrations or any step run.
    /// </summary>
    [Fact]
    public async Task ACardsTableOnAnUnmarkedDatabaseIsRefusedBeforeAnyChange()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync("CREATE TABLE public.cards (id uuid PRIMARY KEY);", Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(TargetDatabaseRefusalReasons.AdoptedTablesUnmarked, refusal.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
    }

    [Fact]
    public async Task TheCollectionStepRunsAfterTheCatalogStep()
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Migrate, fixture.TargetSettings());
        var steps = services.GetServices<ITargetMigrationStep>().OrderBy(static step => step.Order).ToList();

        var collection = Assert.Single(steps, static step => step is CollectionShapeStep);
        var index = steps.IndexOf(collection);
        Assert.Equal(750, TargetMigrationStepOrder.CollectionShape);
        Assert.Equal(TargetMigrationStepOrder.CollectionShape, collection.Order);
        Assert.IsType<CatalogShapeStep>(steps[index - 1]);
        Assert.Contains(
            services.GetServices<TargetAdoptedTable>(),
            static table => table is { Schema: "public", Name: "cards" });
    }

    // Gating.

    /// <summary>
    /// The collection state (Decision 2): available only with the marker verified, the
    /// <c>collection</c> row naming v1, and the <c>catalog</c> row naming the catalog
    /// manifest this build expects; catalog import readiness is not consulted.
    /// </summary>
    [Fact]
    public async Task TheCollectionStateFollowsTheShapeRowsAndTheMarker()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await using var guarded = await TargetServices.CreateGuardedAsync(fixture.TargetSettings(), Cancellation);
        var probe = guarded.GetRequiredService<ICollectionStateProbe>();

        Assert.Equal(
            new CollectionStateResult(CollectionState.Available, CollectionStateProbe.AvailableReason),
            await probe.ObserveAsync(Cancellation));

        await SetCollectionRowAsync("v0");
        Assert.Equal(
            new CollectionStateResult(CollectionState.Incompatible, CollectionStateProbe.ShapeIncompatibleReason),
            await probe.ObserveAsync(Cancellation));

        await SetCollectionRowAsync(null);
        Assert.Equal(
            new CollectionStateResult(CollectionState.Absent, CollectionStateProbe.ShapeAbsentReason),
            await probe.ObserveAsync(Cancellation));

        await SetCollectionRowAsync(CollectionShape.ManifestVersion);
        await fixture.SetCatalogShapeVersionAsMigratorAsync("v2", Cancellation);
        Assert.Equal(
            new CollectionStateResult(CollectionState.Incompatible, CollectionStateProbe.CatalogShapeIncompatibleReason),
            await probe.ObserveAsync(Cancellation));

        await fixture.SetCatalogShapeVersionAsMigratorAsync(null, Cancellation);
        Assert.Equal(
            new CollectionStateResult(CollectionState.Incompatible, CollectionStateProbe.CatalogShapeIncompatibleReason),
            await probe.ObserveAsync(Cancellation));

        await fixture.MigrateAsync(Cancellation);
        Assert.Equal(CatalogShapeVersion.ManifestVersion, CatalogShape.ManifestVersion);
        Assert.Equal(CollectionState.Available, (await probe.ObserveAsync(Cancellation)).State);

        // A provider whose one-shot guard has not verified the marker keeps the gate closed.
        await using var unguarded = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());
        Assert.Equal(
            new CollectionStateResult(CollectionState.Incompatible, CollectionStateProbe.MarkerUnverifiedReason),
            await unguarded.GetRequiredService<ICollectionStateProbe>().ObserveAsync(Cancellation));
    }

    [Fact]
    public async Task AnUnmigratedDatabaseIsAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());

        var state = await services.GetRequiredService<ICollectionStateProbe>().ObserveAsync(Cancellation);

        Assert.Equal(new CollectionStateResult(CollectionState.Absent, CollectionStateProbe.ShapeAbsentReason), state);
    }

    // Grants and facts.

    /// <summary>
    /// The web role reads and writes <c>cards</c> and cannot truncate, alter, reference,
    /// or own it.
    /// </summary>
    [Fact]
    public async Task TheWebRoleHasCardsDmlButNothingMore()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(
            "SELECT=True,INSERT=True,UPDATE=True,DELETE=True,TRUNCATE=False,REFERENCES=False,TRIGGER=False,owner=False",
            await fixture.ScalarTargetAdminAsync<string>(
                $"""
                SELECT string_agg(privilege || '=' || initcap(has_table_privilege('{PostgreSqlFixture.TargetWeb}', 'public.cards', privilege)::text), ',' ORDER BY ordinal)
                       || ',owner=' || initcap((pg_catalog.pg_get_userbyid((SELECT relowner FROM pg_catalog.pg_class WHERE oid = 'public.cards'::regclass)) = '{PostgreSqlFixture.TargetWeb}')::text)
                FROM unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE', 'TRUNCATE', 'REFERENCES', 'TRIGGER']) WITH ORDINALITY AS p (privilege, ordinal)
                """,
                Cancellation));

        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(connection, "SELECT count(*) FROM public.cards; DELETE FROM public.cards WHERE false;");
        foreach (var sql in new[]
                 {
                     "TRUNCATE public.cards",
                     "ALTER TABLE public.cards ADD COLUMN extra text",
                     "CREATE INDEX web_cards_index ON public.cards (name)",
                     "UPDATE grimoire_platform.target_shape_versions SET origin = 'web' WHERE shape = 'collection'"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(denied.SqlState is PostgresErrorCodes.InsufficientPrivilege, $"{sql}: {denied.SqlState}");
        }
    }

    public static TheoryData<string> ForbiddenPrivileges() => new()
    {
        "GRANT TRUNCATE ON TABLE public.cards TO PUBLIC;",
        "GRANT REFERENCES ON TABLE public.cards TO PUBLIC;",
        "GRANT REFERENCES (id) ON TABLE public.cards TO PUBLIC;",
        "GRANT TRIGGER ON TABLE public.cards TO PUBLIC;"
    };

    /// <summary>
    /// A forbidden privilege on <c>cards</c> that <c>migrate</c>'s own revokes cannot remove
    /// fails the fact check, and the failed run rolls its grants back.
    /// </summary>
    [Theory]
    [MemberData(nameof(ForbiddenPrivileges))]
    public async Task AForbiddenCardsPrivilegeFailsTheFactCheck(string tamperSql)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.TargetWeb));
        await fixture.ExecuteTargetAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureTargetSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Contains(CollectionFact, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureTargetSecuritySnapshotAsync(Cancellation));
    }

    /// <summary>
    /// A missing <c>cards</c> grant and web-role ownership are fact violations, and the next
    /// <c>migrate</c> restores the grant.
    /// </summary>
    [Fact]
    public async Task AMissingOrOwnedCardsPrivilegeIsAFactViolation()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(
            $"REVOKE DELETE ON TABLE public.cards FROM {PostgreSqlFixture.TargetWeb};",
            Cancellation);

        Assert.Equal(
            ["it lacks SELECT, INSERT, UPDATE, or DELETE on the collection table"],
            await ViolationsAsync(PostgreSqlFixture.TargetWeb));

        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.TargetWeb));

        await fixture.ExecuteTargetAdminAsync(
            $"ALTER TABLE public.cards OWNER TO {PostgreSqlFixture.TargetWeb};",
            Cancellation);
        Assert.Contains("it owns the collection table", await ViolationsAsync(PostgreSqlFixture.TargetWeb));
    }

    private static TargetMigrationArguments Adopt(TargetDatabaseIdentity identity) => new(false, identity, null);

    private static (string Version, string Origin) ShapeRow((string Version, string Origin, DateTime StampedAt)? row)
    {
        Assert.NotNull(row);
        return (row.Value.Version, row.Value.Origin);
    }

    private async Task LoadPhoenixMigratedAsync()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.LoadPhoenixMigratedSchemaAsync(Cancellation);
    }

    private Task<long> CountPlatformSchemasAsync()
    {
        return fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
            Cancellation);
    }

    private async Task SetCollectionRowAsync(string? version)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetMigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            version is null
                ? "DELETE FROM grimoire_platform.target_shape_versions WHERE shape = 'collection';"
                : """
                  INSERT INTO grimoire_platform.target_shape_versions (shape, manifest_version, origin, stamped_at)
                  VALUES ('collection', @version, 'created', now())
                  ON CONFLICT (shape) DO UPDATE SET manifest_version = excluded.manifest_version;
                  """,
            connection);
        if (version is not null)
        {
            command.Parameters.AddWithValue("version", NpgsqlDbType.Text, version);
        }

        Assert.Equal(1, await command.ExecuteNonQueryAsync(Cancellation));
    }

    private async Task<(string Version, string Origin, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, origin, stamped_at FROM grimoire_platform.target_shape_versions WHERE shape = 'collection'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        if (!await reader.ReadAsync(Cancellation))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetString(1), reader.GetDateTime(2));
    }

    private async Task<string?> MismatchAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await CollectionShape.MismatchAsync(new ReadOnlyStatementExecutor(connection, null), Cancellation);
    }

    private async Task<IReadOnlyCollection<string>> ProjectCollectionAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await LegacyIdentityShapeProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            [CollectionShape.QualifiedTableName],
            [],
            Cancellation);
        return [.. snapshot.CanonicalLines()];
    }

    /// <summary>The collection table's projected shape lines, for a no-change comparison.</summary>
    private async Task<string> DumpCollectionAsync()
    {
        return string.Join('\n', (await ProjectCollectionAsync()).Order(StringComparer.Ordinal));
    }

    /// <summary>Every collection fact the web role violates, in evaluation order.</summary>
    private async Task<IReadOnlyList<string>> ViolationsAsync(string role)
    {
        var facts = new CollectionShapeStep(NullLogger<CollectionShapeStep>.Instance).PrivilegeFacts;
        await using var connection = new NpgsqlConnection(fixture.TargetMigratorConnectionString);
        await connection.OpenAsync(Cancellation);
        var violations = new List<string>();
        foreach (var fact in facts)
        {
            await using var command = new NpgsqlCommand($"SELECT ({fact.ViolationSql})", connection);
            command.Parameters.AddWithValue("role", NpgsqlDbType.Name, role);
            if (await command.ExecuteScalarAsync(Cancellation) is not false && !violations.Contains(fact.Violation))
            {
                violations.Add(fact.Violation);
            }
        }

        return violations;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Cancellation);
    }
}
