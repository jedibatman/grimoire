using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The catalog shape's own PostgreSQL collection: one fixture container shared by the
/// shape step tests, each of which resets the target database first.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class CatalogShapePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "catalog-shape-postgresql";
}

/// <summary>
/// The <c>migrate</c> catalog shape step (task 3.1) and the catalog grants and facts
/// (task 3.2), through the production <c>migrate</c> against a real PostgreSQL 16
/// server: create on a clean or adopted identity-only database, upgrade of a database
/// Phoenix's own migrations built (the pinned <c>phoenix-migrated.schema.sql</c>, made
/// by <c>mix ecto.migrate</c> as a non-superuser role and loaded here as the migration
/// role), exact verify, every refusal by object class, the optional <c>oban_jobs</c>
/// foreign keys, and the web role's catalog privileges.
/// </summary>
[Collection(CatalogShapePostgreSqlTestGroup.Name)]
public sealed class CatalogShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CatalogFact = "it can truncate, reference, or add a trigger to a catalog table";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create.

    [Fact]
    public async Task CleanDatabaseGetsTheV3ShapeAndExtensionsAndIsStampedCreated()
    {
        await fixture.ResetAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation);

        var row = await ReadShapeRowAsync();
        Assert.Equal(("v3", CatalogShapeStep.OriginCreated), (row!.Value.Version, row.Value.Origin));
        Assert.Equal("v3", CatalogShape.ManifestVersion);
        var comparison = await CompareAsync(obanJobsExists: false);
        Assert.True(comparison.MatchesCurrent, comparison.CurrentMismatch);
        Assert.False(comparison.MatchesPhoenix);
        Assert.Equal(
            "fuzzystrmatch:public,pg_trgm:public",
            await fixture.ScalarTargetAdminAsync<string>(
                """
                SELECT string_agg(e.extname || ':' || n.nspname, ',' ORDER BY e.extname)
                FROM pg_catalog.pg_extension AS e
                JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
                WHERE e.extname IN ('pg_trgm', 'fuzzystrmatch')
                """,
                Cancellation));
        Assert.Equal(0L, await CountObanForeignKeysAsync());
    }

    /// <summary>A verify run that finds the current row changes nothing, the stamp included.</summary>
    [Fact]
    public async Task VerifyOfTheCurrentShapeWritesNothing()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        var before = await ReadShapeRowAsync();
        var shapeBefore = await DumpCatalogAsync();

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(before, await ReadShapeRowAsync());
        Assert.Equal(shapeBefore, await DumpCatalogAsync());
    }

    [Fact]
    public async Task AdoptedIdentityOnlyDatabaseGetsTheShapeStampedCreated()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));

        Assert.Equal(("v3", CatalogShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
        Assert.True((await CompareAsync(obanJobsExists: false)).MatchesCurrent);
    }

    /// <summary>
    /// An adoption run on an identity-only database that also holds <c>oban_jobs</c> takes
    /// the create path, adds the three Phoenix foreign keys, and a later run verifies them.
    /// </summary>
    [Fact]
    public async Task AdoptedIdentityOnlyDatabaseBesideObanJobsGetsTheShapeAndTheObanForeignKeys()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(ObanJobsSql, Cancellation);

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));
        var shape = await DumpCatalogAsync();
        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(("v3", CatalogShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
        Assert.Equal(3L, await CountObanForeignKeysAsync());
        Assert.True((await CompareAsync(obanJobsExists: true)).MatchesCurrent);
        Assert.Equal(shape, await DumpCatalogAsync());
    }

    /// <summary>
    /// Beside an <c>oban_jobs</c> the migration role can reference, the create path adds
    /// the three Phoenix foreign keys too, and a later run verifies them.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateBesideObanJobsAddsTheObanForeignKeys(bool migratorOwnsObanJobs)
    {
        await fixture.ResetAsync(Cancellation);
        if (migratorOwnsObanJobs)
        {
            await fixture.ExecuteTargetMigratorAsync(ObanJobsSql, Cancellation);
        }
        else
        {
            await fixture.ExecuteTargetAdminAsync(
                ObanJobsSql + $"GRANT REFERENCES ON TABLE public.oban_jobs TO {PostgreSqlFixture.TargetMigrator};",
                Cancellation);
        }

        await fixture.MigrateAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(3L, await CountObanForeignKeysAsync());
        Assert.True((await CompareAsync(obanJobsExists: true)).MatchesCurrent);
        Assert.Equal(("v3", CatalogShapeStep.OriginCreated), ShapeRow(await ReadShapeRowAsync()));
    }

    [Fact]
    public async Task ObanJobsTheMigrationRoleCannotReferenceIsRefusedAsOwnershipBeforeAnyChange()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(ObanJobsSql, Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
    }

    /// <summary>
    /// Create the catalog shape beside a Phoenix job table: on an adopted identity-only
    /// database whose <c>oban_jobs</c> the administrator owns and the migration role cannot
    /// reference, the preflight refuses with <c>ownership</c>, nothing changes, and the
    /// identity step never stamps the marker.
    /// </summary>
    [Fact]
    public async Task AnAdoptedIdentityDatabaseBesideAnUnreferenceableObanJobsIsRefusedAsOwnershipWithoutAMarker()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(ObanJobsSql, Cancellation);
        Assert.False(
            await fixture.ScalarTargetAdminAsync<bool>(
                $"SELECT pg_catalog.has_table_privilege('{PostgreSqlFixture.TargetMigrator}', 'public.oban_jobs', 'REFERENCES')",
                Cancellation));
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity), logs));

        Assert.Equal(
            (CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
        Assert.Equal(
            CatalogShapeStep.OwnershipObjectClass,
            Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1210).Properties["objectClass"] as string);
    }

    // Upgrade of the database Phoenix's own migrations built.

    /// <summary>
    /// An adoption run on the Phoenix-migrated database adds the target additions in one
    /// transaction, keeps every row, keeps the <c>oban_jobs</c> foreign keys, and stamps
    /// <c>upgraded</c>. Its preflight ran before <c>target_shape_versions</c> and
    /// <c>grimoire_operations</c> existed. A later plain run verifies without a change.
    /// </summary>
    [Fact]
    public async Task PhoenixMigratedDatabaseIsUpgradedKeepingItsRows()
    {
        await LoadPhoenixMigratedAsync();
        await fixture.ExecuteTargetMigratorAsync(PhoenixRowsSql, Cancellation);
        Assert.True((await CompareAsync(obanJobsExists: true)).MatchesPhoenix);
        var phoenixColumns = await ReadColumnsAsync(PhoenixDigestTables);
        var phoenixBefore = await DigestColumnsAsync(phoenixColumns);
        Assert.All(PhoenixDigestTables, table => Assert.Contains(table + "=1:", phoenixBefore, StringComparison.Ordinal));

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));

        Assert.Equal(("v3", CatalogShapeStep.OriginUpgraded), ShapeRow(await ReadShapeRowAsync()));
        Assert.True((await CompareAsync(obanJobsExists: true)).MatchesCurrent);
        Assert.Equal(3L, await CountObanForeignKeysAsync());

        // Every Phoenix column value of every row, the oban_jobs links included, is kept.
        Assert.Equal(phoenixBefore, await DigestColumnsAsync(phoenixColumns));
        Assert.Equal(
            "4242|4242|4242",
            await fixture.ScalarTargetAdminAsync<string>(
                """
                SELECT concat_ws('|',
                    (SELECT i.oban_job_id FROM public.catalog_imports AS i JOIN public.oban_jobs AS o ON o.id = i.oban_job_id),
                    (SELECT p.oban_job_id FROM public.catalog_pricing_refreshes AS p JOIN public.oban_jobs AS o ON o.id = p.oban_job_id),
                    (SELECT e.snapshot_job_id FROM public.catalog_refresh_signal_evaluations AS e JOIN public.oban_jobs AS o ON o.id = e.snapshot_job_id))
                """,
                Cancellation));
        Assert.Equal(
            "snapshot|<null>",
            await fixture.ScalarTargetAdminAsync<string>(
                "SELECT source_kind || '|' || coalesce(target_job_id::text, '<null>') FROM public.catalog_imports WHERE id = '90000000-0000-4000-8000-000000000001'",
                Cancellation));

        var shape = await DumpCatalogAsync();
        await fixture.MigrateAsync(Cancellation);
        Assert.Equal(("v3", CatalogShapeStep.OriginUpgraded), ShapeRow(await ReadShapeRowAsync()));
        Assert.Equal(shape, await DumpCatalogAsync());
    }

    /// <summary>
    /// A Phoenix-migrated database without <c>oban_jobs</c> upgrades to the v3 form that
    /// has no <c>oban_jobs</c> foreign keys, and a later run verifies it.
    /// </summary>
    [Fact]
    public async Task PhoenixMigratedDatabaseWithoutObanJobsIsUpgradedWithoutTheObanForeignKeys()
    {
        await LoadPhoenixMigratedAsync();
        await fixture.ExecuteTargetMigratorAsync("DROP TABLE public.oban_jobs CASCADE;", Cancellation);
        Assert.True((await CompareAsync(obanJobsExists: false)).MatchesPhoenix);

        await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));
        var shape = await DumpCatalogAsync();
        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(("v3", CatalogShapeStep.OriginUpgraded), ShapeRow(await ReadShapeRowAsync()));
        Assert.Equal(0L, await CountObanForeignKeysAsync());
        Assert.True((await CompareAsync(obanJobsExists: false)).MatchesCurrent);
        Assert.Equal(shape, await DumpCatalogAsync());
    }

    /// <summary>
    /// The upgrade is one transaction: when its DDL fails part way (here, an administrator's
    /// event trigger rejects the last index it creates), no target addition stays and no
    /// shape row is written.
    /// </summary>
    [Fact]
    public async Task AFailedUpgradeLeavesNoTargetAddition()
    {
        await LoadPhoenixMigratedAsync();
        await fixture.ExecuteTargetAdminAsync(
            """
            CREATE SCHEMA catalog_test_hooks;
            CREATE FUNCTION catalog_test_hooks.fail_last_addition() RETURNS event_trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF EXISTS (
                    SELECT 1 FROM pg_catalog.pg_event_trigger_ddl_commands() AS command
                    WHERE command.object_identity = 'public.catalog_refresh_signal_evaluations_target_snapshot_job_id_index')
                THEN
                    RAISE EXCEPTION 'injected catalog upgrade failure';
                END IF;
            END $$;
            GRANT USAGE ON SCHEMA catalog_test_hooks TO PUBLIC;
            CREATE EVENT TRIGGER catalog_test_fail_last_addition ON ddl_command_end
                WHEN TAG IN ('CREATE INDEX') EXECUTE FUNCTION catalog_test_hooks.fail_last_addition();
            """,
            Cancellation);

        try
        {
            var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
            var failure = await Assert.ThrowsAnyAsync<Exception>(() => fixture.MigrateAsync(Cancellation, Adopt(identity)));
            Assert.Contains(
                PostgresErrorCodes.RaiseException,
                Unwrap(failure).OfType<PostgresException>().Select(static exception => exception.SqlState));
        }
        finally
        {
            await fixture.ExecuteTargetAdminAsync(
                "DROP EVENT TRIGGER catalog_test_fail_last_addition; DROP SCHEMA catalog_test_hooks CASCADE;",
                Cancellation);
        }

        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                """
                SELECT count(*)
                FROM pg_catalog.pg_attribute AS a
                WHERE a.attrelid IN (
                        'public.catalog_imports'::regclass,
                        'public.catalog_pricing_refreshes'::regclass,
                        'public.catalog_refresh_signal_evaluations'::regclass)
                  AND a.attname IN ('target_job_id', 'target_snapshot_job_id')
                  AND NOT a.attisdropped
                """,
                Cancellation));
        Assert.Null(await ReadShapeRowAsync());
        Assert.True((await CompareAsync(obanJobsExists: true)).MatchesPhoenix);
    }

    /// <summary>
    /// Another relation already holding the name of an index the create or upgrade would add
    /// is refused by the read-only preflight, so an adoption run refuses before the marker
    /// stamp and nothing changes.
    /// </summary>
    [Theory]
    [InlineData(false, "catalog_imports_started_at_index")]
    [InlineData(true, "catalog_refresh_signal_evaluations_target_snapshot_job_id_index")]
    public async Task AnIndexNameHeldByAnotherRelationIsRefusedBeforeAnyChange(bool phoenixMigrated, string name)
    {
        if (phoenixMigrated)
        {
            await LoadPhoenixMigratedAsync();
        }
        else
        {
            await fixture.ResetAsync(Cancellation);
            await fixture.CreatePhoenixIdentityAsync(Cancellation);
        }

        await fixture.ExecuteTargetMigratorAsync($"CREATE SEQUENCE public.{name};", Cancellation);
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.Equal(
            (CatalogShapeStep.NameCollisionReason, CatalogShapeStep.NameCollisionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>
    /// A standalone type in <c>public</c> holding a catalog table's name would make the
    /// create path's <c>CREATE TABLE</c> fail, so the preflight refuses it before any change.
    /// </summary>
    [Theory]
    [InlineData("CREATE TYPE public.catalog_sets AS ENUM ('set');")]
    [InlineData("CREATE DOMAIN public.catalog_prints AS text;")]
    public async Task ATypeNamedLikeACatalogTableIsRefusedBeforeAnyChange(string typeSql)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(typeSql, Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.NameCollisionReason, CatalogShapeStep.TypeCollisionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>
    /// A missing extension that the migration role cannot install, because it lacks
    /// <c>CREATE</c> on the database, refuses an adoption run in its read-only preflight:
    /// nothing changes, and no platform schema or marker is created.
    /// </summary>
    [Fact]
    public async Task AMissingExtensionTheMigrationRoleCannotInstallIsRefusedBeforeTheMarkerStamp()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.CreatePhoenixIdentityAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(
            $"REVOKE CREATE ON DATABASE {PostgreSqlFixture.TargetDatabase} FROM {PostgreSqlFixture.TargetMigrator};",
            Cancellation);
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_extension WHERE extname IN ('pg_trgm', 'fuzzystrmatch')",
                Cancellation));
        var identity = await fixture.ReadTargetIdentityAsync(Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(Cancellation, Adopt(identity)));

        Assert.Equal(
            (CatalogShapeStep.ExtensionPrivilegeReason, CatalogShapeStep.ExtensionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>
    /// Every path installs the extensions: a database whose tables match but which lacks
    /// <c>fuzzystrmatch</c> gains it on verify (created) and on upgrade (Phoenix-migrated).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMissingExtensionIsInstalledOnVerifyAndUpgrade(bool phoenixMigrated)
    {
        if (phoenixMigrated)
        {
            await LoadPhoenixMigratedAsync();
            await fixture.ExecuteTargetMigratorAsync("DROP EXTENSION fuzzystrmatch;", Cancellation);
            await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));
        }
        else
        {
            await fixture.ResetAsync(Cancellation);
            await fixture.MigrateAsync(Cancellation);
            await fixture.ExecuteTargetMigratorAsync("DROP EXTENSION fuzzystrmatch;", Cancellation);
            await fixture.MigrateAsync(Cancellation);
        }

        Assert.Equal(
            "fuzzystrmatch:public,pg_trgm:public",
            await fixture.ScalarTargetAdminAsync<string>(
                """
                SELECT string_agg(e.extname || ':' || n.nspname, ',' ORDER BY e.extname)
                FROM pg_catalog.pg_extension AS e
                JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
                WHERE e.extname IN ('pg_trgm', 'fuzzystrmatch')
                """,
                Cancellation));
        Assert.True((await CompareAsync(obanJobsExists: phoenixMigrated)).MatchesCurrent);
        Assert.Equal(
            ("v3", phoenixMigrated ? CatalogShapeStep.OriginUpgraded : CatalogShapeStep.OriginCreated),
            ShapeRow(await ReadShapeRowAsync()));
    }

    /// <summary>
    /// A verify run that restamps an older or missing row keeps the origin the row records,
    /// and with no row records the origin the database implies: <c>upgraded</c> on an
    /// adopted database, <c>created</c> on a created one.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task ARestampKeepsTheRecordedOrigin(bool phoenixMigrated, bool deleteRow)
    {
        var origin = phoenixMigrated ? CatalogShapeStep.OriginUpgraded : CatalogShapeStep.OriginCreated;
        if (phoenixMigrated)
        {
            await LoadPhoenixMigratedAsync();
            await fixture.MigrateAsync(Cancellation, Adopt(await fixture.ReadTargetIdentityAsync(Cancellation)));
        }
        else
        {
            await fixture.ResetAsync(Cancellation);
            await fixture.MigrateAsync(Cancellation);
        }

        await fixture.SetCatalogShapeVersionAsMigratorAsync(deleteRow ? null : "v2", Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(("v3", origin), ShapeRow(await ReadShapeRowAsync()));
    }

    /// <summary>The Phoenix form on a database the target created is refused, not upgraded.</summary>
    [Fact]
    public async Task ThePhoenixFormOnACreatedDatabaseIsRefused()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(
            """
            ALTER TABLE public.catalog_imports DROP COLUMN target_job_id;
            ALTER TABLE public.catalog_pricing_refreshes DROP COLUMN target_job_id;
            ALTER TABLE public.catalog_refresh_signal_evaluations DROP COLUMN target_snapshot_job_id;
            """,
            Cancellation);
        Assert.True((await CompareAsync(obanJobsExists: false)).MatchesPhoenix);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal((CatalogShapeStep.ShapeMismatchReason, "column"), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
    }

    // Refusals by object class, before any change.

    public static TheoryData<string, string> Mismatches() => new()
    {
        { "DROP TABLE public.catalog_refresh_signal_evaluations;", "table" },
        { "ALTER TABLE public.catalog_sets ENABLE ROW LEVEL SECURITY;", "table" },
        { "ALTER TABLE public.catalog_sets ADD COLUMN extra text;", "column" },
        { "ALTER TABLE public.catalog_sets ALTER COLUMN name DROP NOT NULL;", "column" },
        { "CREATE INDEX catalog_sets_extra_index ON public.catalog_sets (name);", "index" },
        { "DROP INDEX public.catalog_imports_target_job_id_index;", "index" },
        { "ALTER TABLE public.catalog_sets ADD CONSTRAINT catalog_sets_extra_check CHECK (code <> '');", "constraint" },
        { "ALTER TABLE public.catalog_imports DROP CONSTRAINT catalog_imports_target_job_id_fkey;", "constraint" },
        {
            """
            CREATE FUNCTION public.catalog_extra_trigger() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$;
            CREATE TRIGGER catalog_sets_extra BEFORE INSERT ON public.catalog_sets FOR EACH ROW EXECUTE FUNCTION public.catalog_extra_trigger();
            """,
            "trigger"
        },
        { "CREATE RULE catalog_sets_extra AS ON DELETE TO public.catalog_sets DO INSTEAD NOTHING;", "rule" },
        { "CREATE POLICY catalog_sets_extra ON public.catalog_sets USING (true);", "policy" },

        // The extension's member functions belong to the bootstrap superuser, so only the
        // administrator can move it; the AsAdministrator prefix marks that one tamper.
        { AsAdministrator + "CREATE SCHEMA catalog_extensions; ALTER EXTENSION pg_trgm SET SCHEMA catalog_extensions;", "extension" }
    };

    private const string AsAdministrator = "-- as administrator\n";

    [Theory]
    [MemberData(nameof(Mismatches))]
    public async Task AMismatchedShapeIsRefusedByObjectClassWithoutChanges(string tamperSql, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(SentinelSetSql, Cancellation);
        if (tamperSql.StartsWith(AsAdministrator, StringComparison.Ordinal))
        {
            await fixture.ExecuteTargetAdminAsync(tamperSql, Cancellation);
        }
        else
        {
            await fixture.ExecuteTargetMigratorAsync(tamperSql, Cancellation);
        }

        var before = await fixture.DumpTargetAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal((CatalogShapeStep.ShapeMismatchReason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));

        // Diagnose a catalog shape refusal: one structured event names the differing object
        // class and the expected manifest version, and no event carries row data or a
        // connection detail.
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1210);
        Assert.Equal(
            ("CatalogShapeRefused", CatalogShapeStep.ShapeMismatchReason, objectClass, CatalogShape.ManifestVersion),
            (diagnosed.EventId.Name, diagnosed.Properties["reason"] as string, diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"] as string));
        Assert.Equal("v3", diagnosed.Properties["manifestVersion"] as string);
        var connection = new NpgsqlConnectionStringBuilder(fixture.TargetMigratorConnectionString);
        string[] forbidden =
        [
            SentinelSetName, SentinelSetCode, connection.Password!, connection.Username!, connection.Database!,
            "Host=", "Password=", "Username=", connection.Host + ":" + connection.Port
        ];
        Assert.All(logs.Entries, entry => Assert.All(forbidden, text => Assert.DoesNotContain(text, entry.SearchableText, StringComparison.OrdinalIgnoreCase)));
    }

    private const string SentinelSetCode = "zzsentinel";

    private const string SentinelSetName = "Sentinel Row Value";

    private const string SentinelSetSql = $"""
        INSERT INTO public.catalog_sets (code, scryfall_id, name, inserted_at, updated_at)
        VALUES ('{SentinelSetCode}', '91000000-0000-4000-8000-000000000001', '{SentinelSetName}', now(), now());
        """;

    /// <summary>
    /// The six tables are registered as adopted: a catalog table on an unmarked database
    /// is refused by the guard before platform migrations or any step run.
    /// </summary>
    [Fact]
    public async Task ACatalogTableOnAnUnmarkedDatabaseIsRefusedBeforeAnyChange()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync("CREATE TABLE public.catalog_sets (code text PRIMARY KEY);", Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(TargetDatabaseRefusalReasons.AdoptedTablesUnmarked, refusal.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
    }

    [Fact]
    public async Task ACatalogTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync("ALTER TABLE public.catalog_prints OWNER TO CURRENT_USER;", Cancellation);
        var before = await fixture.DumpTargetAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpTargetAsync(Cancellation));
    }

    /// <summary>
    /// On an adoption run every catalog refusal comes from the read-only preflight, so
    /// the identity step never stamps the marker and nothing changes.
    /// </summary>
    [Theory]
    [InlineData("ALTER TABLE public.catalog_sets ADD COLUMN extra text;", false, CatalogShapeStep.ShapeMismatchReason, "column")]
    [InlineData("DROP TABLE public.catalog_refresh_signal_evaluations;", false, CatalogShapeStep.ShapeMismatchReason, "table")]
    [InlineData("ALTER TABLE public.catalog_imports DROP CONSTRAINT catalog_imports_oban_job_id_fkey;", false, CatalogShapeStep.ShapeMismatchReason, "constraint")]
    [InlineData("ALTER TABLE public.catalog_sets OWNER TO CURRENT_USER;", true, CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass)]
    [InlineData("ALTER TABLE public.oban_jobs OWNER TO CURRENT_USER;", true, CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass)]
    public async Task AnAdoptionRunRefusesEveryCatalogProblemBeforeTheMarkerStamp(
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
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>
    /// An <c>oban_jobs</c> that appears after the target created the shape is a mismatch:
    /// the shape then lacks the foreign keys that table's presence requires.
    /// </summary>
    [Fact]
    public async Task ObanJobsAddedAfterCreateIsAConstraintMismatch()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetMigratorAsync(ObanJobsSql, Cancellation);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal((CatalogShapeStep.ShapeMismatchReason, "constraint"), (refusal.Reason, refusal.ObjectClass));
    }

    [Fact]
    public async Task TheCatalogStepRunsAfterTheOperationsStep()
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Migrate, fixture.TargetSettings());
        var steps = services.GetServices<ITargetMigrationStep>().OrderBy(static step => step.Order).ToList();

        // The collection shape step (750) follows it, because cards references catalog_prints.
        var catalog = Assert.Single(steps, static step => step is CatalogShapeStep);
        var index = steps.IndexOf(catalog);
        Assert.Equal(TargetMigrationStepOrder.CatalogShape, catalog.Order);
        Assert.Equal(700, TargetMigrationStepOrder.CatalogShape);
        Assert.Equal(TargetMigrationStepOrder.OperationsMigrations, steps[index - 1].Order);
        Assert.Equal(TargetMigrationStepOrder.CollectionShape, steps[index + 1].Order);
    }

    // Grants and facts (task 3.2).

    /// <summary>
    /// The web role reads and writes the six tables and stages in temporary tables, and
    /// cannot truncate them, change them, create in <c>public</c> or
    /// <c>grimoire_operations</c>, or write the shape-version record.
    /// </summary>
    [Fact]
    public async Task TheWebRoleHasCatalogDmlAndTemporaryButNoDdl()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);

        await using var connection = new NpgsqlConnection(fixture.TargetWebConnectionString);
        await connection.OpenAsync(Cancellation);
        await ExecuteAsync(
            connection,
            """
            INSERT INTO public.catalog_sets (code, scryfall_id, name, inserted_at, updated_at)
            VALUES ('WEB', '90000000-0000-4000-8000-0000000000aa', 'Web', now(), now());
            UPDATE public.catalog_sets SET name = 'Web 2' WHERE code = 'WEB';
            SELECT count(*) FROM public.catalog_sets;
            DELETE FROM public.catalog_sets WHERE code = 'WEB';
            CREATE TEMPORARY TABLE catalog_staging (id uuid) ON COMMIT DROP;
            """);

        foreach (var sql in new[]
                 {
                     "TRUNCATE public.catalog_sets",
                     "ALTER TABLE public.catalog_sets ADD COLUMN extra text",
                     "CREATE INDEX web_index ON public.catalog_sets (name)",
                     "CREATE TABLE public.web_table (id integer)",
                     "CREATE TABLE grimoire_operations.web_table (id integer)",
                     "INSERT INTO grimoire_platform.target_shape_versions (shape, manifest_version, origin, stamped_at) VALUES ('web', 'v0', 'web', now())",
                     "UPDATE grimoire_platform.target_shape_versions SET origin = 'web'",
                     "DELETE FROM grimoire_platform.target_shape_versions"
                 })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(connection, sql));
            Assert.True(
                denied.SqlState is PostgresErrorCodes.InsufficientPrivilege,
                $"{sql}: {denied.SqlState}");
        }
    }

    public static TheoryData<string, string> ForbiddenPrivileges() => new()
    {
        { "GRANT TRUNCATE ON TABLE public.catalog_prints TO PUBLIC;", CatalogFact },
        { "GRANT TRUNCATE ON TABLE public.catalog_prints TO PUBLIC;", "it can truncate a table" },
        { "GRANT REFERENCES ON TABLE public.catalog_sets TO PUBLIC;", CatalogFact },
        { "GRANT REFERENCES (code) ON TABLE public.catalog_sets TO PUBLIC;", CatalogFact },
        { "GRANT TRIGGER ON TABLE public.catalog_imports TO PUBLIC;", CatalogFact },
        { "GRANT INSERT ON TABLE grimoire_platform.target_shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT UPDATE ON TABLE grimoire_platform.target_shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT DELETE ON TABLE grimoire_platform.target_shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT TRUNCATE ON TABLE grimoire_platform.target_shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT CREATE ON SCHEMA public TO PUBLIC;", "it can create objects in the public schema" },
        { $"GRANT CREATE ON DATABASE {PostgreSqlFixture.TargetDatabase} TO PUBLIC;", "it can create schemas in the target database" },
        {
            $"DROP ROLE IF EXISTS catalog_fact_group; CREATE ROLE catalog_fact_group NOLOGIN; GRANT catalog_fact_group TO {PostgreSqlFixture.TargetWeb};",
            "it is a member of a role"
        },
        {
            $"CREATE TABLE public.web_owned (id integer); ALTER TABLE public.web_owned OWNER TO {PostgreSqlFixture.TargetWeb};",
            "it owns the public schema or an object in it"
        },
        {
            $"CREATE FUNCTION public.web_owned() RETURNS integer LANGUAGE sql AS 'SELECT 1'; ALTER FUNCTION public.web_owned() OWNER TO {PostgreSqlFixture.TargetWeb};",
            "it owns the public schema or an object in it"
        }
    };

    /// <summary>
    /// Each forbidden privilege, reaching the web role through <c>PUBLIC</c>, a membership,
    /// or ownership so <c>migrate</c>'s own revokes cannot remove it, fails the fact check,
    /// and the failed run rolls its grants back: a catalog privilege revoked beforehand,
    /// which a committed run would restore, stays revoked, and the security snapshot is
    /// unchanged.
    /// </summary>
    [Theory]
    [MemberData(nameof(ForbiddenPrivileges))]
    public async Task AForbiddenWebPrivilegeFailsTheFactCheck(string tamperSql, string violation)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.TargetWeb));
        await fixture.ExecuteTargetAdminAsync(
            $"REVOKE DELETE ON TABLE public.catalog_oracle_cards FROM {PostgreSqlFixture.TargetWeb};",
            Cancellation);
        await fixture.ExecuteTargetAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureTargetSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureTargetSecuritySnapshotAsync(Cancellation));
        Assert.False(await fixture.ScalarTargetAdminAsync<bool>(
            $"SELECT has_table_privilege('{PostgreSqlFixture.TargetWeb}', 'public.catalog_oracle_cards', 'DELETE')",
            Cancellation));
    }

    /// <summary>
    /// <c>migrate</c> re-grants what the web role must hold, so a missing grant is proved
    /// against the facts directly: without <c>TEMPORARY</c>, catalog DML, or <c>SELECT</c>
    /// on the shape-version record, the facts report it.
    /// </summary>
    [Fact]
    public async Task AMissingWebPrivilegeIsAFactViolation()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteTargetAdminAsync(
            $"""
            REVOKE TEMPORARY ON DATABASE {PostgreSqlFixture.TargetDatabase} FROM {PostgreSqlFixture.TargetWeb};
            REVOKE DELETE ON TABLE public.catalog_oracle_cards FROM {PostgreSqlFixture.TargetWeb};
            REVOKE SELECT ON TABLE grimoire_platform.target_shape_versions FROM {PostgreSqlFixture.TargetWeb};
            """,
            Cancellation);

        var violations = await ViolationsAsync(PostgreSqlFixture.TargetWeb);

        Assert.Equal(
            [
                "it lacks SELECT on the shape-version record",
                "it lacks TEMPORARY on the target database",
                "it lacks SELECT, INSERT, UPDATE, or DELETE on a catalog table"
            ],
            violations);

        // The next migrate restores every grant.
        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.TargetWeb));
    }

    // Manifest.

    [Fact]
    public void TheManifestDeclaresV3WithTheAdditionsAndTheObanForeignKeysApart()
    {
        var manifest = CatalogShape.Manifest;

        Assert.Equal("v3", manifest.Version);
        Assert.Equal(CatalogShape.QualifiedTableNames, manifest.Base.QualifiedTableNames);
        Assert.Equal(["fuzzystrmatch", "pg_trgm"], manifest.Base.ExtensionNames);
        Assert.Equal(
            ["catalog_imports_oban_job_id_fkey", "catalog_pricing_refreshes_oban_job_id_fkey", "catalog_refresh_signal_evaluations_snapshot_job_id_fkey"],
            manifest.ObanForeignKeys.Select(static key => key.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["target_job_id", "target_job_id", "target_snapshot_job_id"],
            manifest.TargetAdditions.Columns.Select(static column => column.Name).Order(StringComparer.Ordinal));
        Assert.Equal(3, manifest.TargetAdditions.Indexes.Count);
        Assert.All(manifest.TargetAdditions.Constraints, static key =>
            Assert.Equal(("grimoire_operations", "jobs", "n"), (key.ReferencedSchema, key.ReferencedTable, key.OnDelete)));
        Assert.Equal(9, manifest.CurrentLines(false).Count - manifest.PhoenixLines(false).Count);
        Assert.Equal(3, manifest.CurrentLines(true).Count - manifest.CurrentLines(false).Count);
        Assert.Equal(3, manifest.PhoenixLines(true).Count - manifest.PhoenixLines(false).Count);
    }

    public static TheoryData<string> InvalidManifestEdits() =>
    [
        "version",
        "obanInBase",
        "additionOutsideBase",
        "extraTable"
    ];

    [Theory]
    [MemberData(nameof(InvalidManifestEdits))]
    public void AnInvalidManifestIsRejected(string edit)
    {
        var document = JsonNode.Parse(ManifestText())!.AsObject();
        switch (edit)
        {
            case "version":
                document["version"] = "v2";
                break;
            case "obanInBase":
                document["constraints"]!.AsArray().Add(document["obanForeignKeys"]![0]!.DeepClone());
                break;
            case "additionOutsideBase":
                var column = document["targetAdditions"]!["columns"]![0]!.DeepClone();
                column["name"] = "not_in_base";
                document["targetAdditions"]!["columns"]!.AsArray().Add(column);
                break;
            default:
                var table = document["tables"]![0]!.DeepClone();
                table["name"] = "catalog_extra";
                document["tables"]!.AsArray().Add(table);
                break;
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToJsonString()));
        Assert.Throws<InvalidOperationException>(() => CatalogShapeManifest.Parse(stream));
    }

    [Fact]
    public void TheUneditedManifestParses()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(ManifestText()));
        Assert.Equal("v3", CatalogShapeManifest.Parse(stream).Version);
    }

    // Helpers.

    private const string ObanJobsSql = "CREATE TABLE public.oban_jobs (id bigserial PRIMARY KEY);";

    /// <summary>
    /// One row in each of the six Phoenix catalog tables, with the two <c>oban_job_id</c>
    /// links and the <c>snapshot_job_id</c> link pointing at one <c>oban_jobs</c> row.
    /// </summary>
    private const string PhoenixRowsSql = """
        INSERT INTO public.oban_jobs (id, worker, args) VALUES (4242, 'Grimoire.Catalog.RefreshWorker', '{"source_kind": "snapshot"}');
        INSERT INTO public.catalog_imports (
            id, game, provider, dataset_type, download_uri, source_updated_at, size, status, card_count,
            started_at, finished_at, inserted_at, updated_at, source_kind, skipped_count, oracle_count,
            print_count, standard_family_print_count, set_count, oban_job_id, selection)
        VALUES (
            '90000000-0000-4000-8000-000000000001', 'mtg', 'scryfall', 'default_cards', 'https://data.example.test/cards.json',
            '2026-06-01 21:36:01', 1234, 'completed', 1, '2026-06-02 00:00:00', '2026-06-02 00:01:00',
            '2026-06-02 00:00:00', '2026-06-02 00:01:00', 'snapshot', 0, 1, 1, 1, 1, 4242, 'full_default_cards');
        INSERT INTO public.catalog_sets (code, scryfall_id, name, set_type, released_at, catalog_import_id, inserted_at, updated_at)
        VALUES ('LDG', '91000000-0000-4000-8000-000000000002', 'Legends Dawn', 'expansion', '2026-01-01',
            '90000000-0000-4000-8000-000000000001', '2026-06-02 00:00:00', '2026-06-02 00:01:00');
        INSERT INTO public.catalog_oracle_cards (
            id, game, provider, name, face_names, search_text, featured_print_id, print_count,
            standard_family_print_count, payload, catalog_import_id, inserted_at, updated_at)
        VALUES (
            '92000000-0000-4000-8000-000000000001', 'mtg', 'scryfall', 'Phoenix Concept', ARRAY['Phoenix Concept'], 'phoenix concept',
            '93000000-0000-4000-8000-000000000001', 1, 1, '{"name": "Phoenix Concept", "cmc": 3.0}',
            '90000000-0000-4000-8000-000000000001', '2026-06-02 00:00:00', '2026-06-02 00:01:00');
        INSERT INTO public.catalog_prints (
            id, oracle_card_id, game, provider, name, set_code, set_name, collector_number, search_text,
            payload, catalog_import_id, inserted_at, updated_at, price_usd, is_foil_available)
        VALUES (
            '93000000-0000-4000-8000-000000000001', '92000000-0000-4000-8000-000000000001', 'mtg', 'scryfall', 'Phoenix Concept',
            'LDG', 'Legends Dawn', '7', 'phoenix concept', '{"name": "Phoenix Concept", "cmc": 3.0}',
            '90000000-0000-4000-8000-000000000001', '2026-06-02 00:00:00', '2026-06-02 00:01:00', 1.23, true);
        INSERT INTO public.catalog_pricing_refreshes (
            id, game, provider, dataset_type, status, matched_print_count, updated_print_count,
            missing_print_count, oban_job_id, started_at, finished_at, inserted_at, updated_at)
        VALUES (
            '94000000-0000-4000-8000-000000000001', 'mtg', 'scryfall', 'default_cards', 'completed', 1, 1, 0, 4242,
            '2026-06-03 00:00:00', '2026-06-03 00:01:00', '2026-06-03 00:00:00', '2026-06-03 00:01:00');
        INSERT INTO public.catalog_refresh_signal_evaluations (
            id, decision, signal_keys, reason_summary, observed_bulk_size, observed_set_codes,
            snapshot_job_id, evaluated_at, inserted_at, updated_at)
        VALUES (
            '95000000-0000-4000-8000-000000000001', 'enqueued', ARRAY['bulk_updated'], 'bulk file changed', 1234, ARRAY['LDG'],
            4242, '2026-06-04 00:00:00', '2026-06-04 00:00:00', '2026-06-04 00:00:00');
        """;

    private static readonly string[] PhoenixDigestTables =
        [.. CatalogShape.QualifiedTableNames.Select(static table => table["public.".Length..]), "oban_jobs"];

    /// <summary>Each table's current columns, as a projection list, read before an upgrade adds any.</summary>
    private async Task<IReadOnlyDictionary<string, string>> ReadColumnsAsync(IReadOnlyList<string> tables)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            """
            SELECT c.relname, string_agg(pg_catalog.quote_ident(a.attname), ', ' ORDER BY a.attnum)
            FROM pg_catalog.pg_attribute AS a
            JOIN pg_catalog.pg_class AS c ON c.oid = a.attrelid
            JOIN pg_catalog.pg_namespace AS n ON n.oid = c.relnamespace
            WHERE n.nspname = 'public' AND c.relname = ANY(@tables) AND a.attnum > 0 AND NOT a.attisdropped
            GROUP BY c.relname
            """,
            connection);
        command.Parameters.AddWithValue("tables", tables.ToArray());
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(Cancellation))
        {
            columns[reader.GetString(0)] = reader.GetString(1);
        }

        Assert.Equal(tables.Order(StringComparer.Ordinal), columns.Keys.Order(StringComparer.Ordinal));
        return columns;
    }

    /// <summary>A per-table row count and digest of exactly <paramref name="columns"/>.</summary>
    private Task<string> DigestColumnsAsync(IReadOnlyDictionary<string, string> columns)
    {
        var tables = string.Join(
            " UNION ALL ",
            columns.Select(static entry =>
                $"SELECT '{entry.Key}' AS name, count(*) AS rows, pg_catalog.md5(COALESCE(pg_catalog.string_agg(r::text, '|' ORDER BY r::text), '')) AS digest " +
                $"FROM (SELECT {entry.Value} FROM public.{entry.Key}) AS r"));
        return fixture.ScalarTargetAdminAsync<string>(
            $"SELECT pg_catalog.string_agg(name || '=' || rows || ':' || digest, ';' ORDER BY name) FROM ({tables}) AS digests",
            Cancellation);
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

    private async Task<(string Version, string Origin, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, origin, stamped_at FROM grimoire_platform.target_shape_versions WHERE shape = 'catalog'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        if (!await reader.ReadAsync(Cancellation))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetString(1), reader.GetDateTime(2));
    }

    private async Task<CatalogShapeComparison> CompareAsync(bool obanJobsExists)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await CatalogShape.CompareAsync(new ReadOnlyStatementExecutor(connection, null), obanJobsExists, Cancellation);
    }

    private Task<long> CountObanForeignKeysAsync()
    {
        return fixture.ScalarTargetAdminAsync<long>(
            """
            SELECT count(*)
            FROM pg_catalog.pg_constraint
            WHERE contype = 'f'
              AND confrelid = coalesce(to_regclass('public.oban_jobs'), 0)
              AND conrelid IN (
                  'public.catalog_imports'::regclass,
                  'public.catalog_pricing_refreshes'::regclass,
                  'public.catalog_refresh_signal_evaluations'::regclass)
            """,
            Cancellation);
    }

    /// <summary>The catalog tables' projected shape lines, for a no-change comparison.</summary>
    private async Task<string> DumpCatalogAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await LegacyIdentityShapeProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            CatalogShape.QualifiedTableNames,
            ["fuzzystrmatch", "pg_trgm"],
            Cancellation);
        return string.Join('\n', snapshot.CanonicalLines().Order(StringComparer.Ordinal));
    }

    /// <summary>Every platform and catalog fact the web role violates, in evaluation order.</summary>
    private async Task<IReadOnlyList<string>> ViolationsAsync(string role)
    {
        var facts = PlatformMigrationRunner.PlatformFacts([.. CatalogShape.QualifiedTableNames, "public.cards", "public.users", "public.external_identities"])
            .Concat(new CatalogShapeStep(NullLogger<CatalogShapeStep>.Instance).PrivilegeFacts);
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

    private static IEnumerable<Exception> Unwrap(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    private static string ManifestText()
    {
        var assembly = typeof(CatalogShapeManifest).Assembly;
        var name = assembly.GetManifestResourceNames().Single(static resource => resource.EndsWith(".CatalogShape.v3.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
