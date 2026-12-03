using System.Text;
using System.Text.Json.Nodes;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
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
using NpgsqlTypes;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The catalog shape's own PostgreSQL collection: one fixture container shared by the
/// shape step tests, each of which resets the database first.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CatalogShapePostgreSqlTestGroup : ICollectionFixture<PostgreSqlFixture>
{
    public const string Name = "catalog-shape-postgresql";
}

/// <summary>
/// The <c>migrate</c> catalog shape step and the catalog grants and facts, through the
/// production <c>migrate</c> against a real PostgreSQL 16 server: create, exact verify,
/// partial and mismatched shapes refused by object class, and the web role's catalog
/// privileges.
/// </summary>
[Collection(CatalogShapePostgreSqlTestGroup.Name)]
public sealed class CatalogShapePostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string CatalogFact = "it can truncate, reference, or add a trigger to a catalog table";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    // Create and verify.

    [Fact]
    public async Task CleanDatabaseGetsTheV1ShapeAndExtensionsAndIsStamped()
    {
        await fixture.ResetAsync(Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
        Assert.Equal("v1", CatalogShape.ManifestVersion);
        var comparison = await CompareAsync();
        Assert.True(comparison.Matches, comparison.MismatchedObjectClass);
        Assert.Equal(
            "fuzzystrmatch:public,pg_trgm:public",
            await fixture.ScalarAdminAsync<string>(
                """
                SELECT string_agg(e.extname || ':' || n.nspname, ',' ORDER BY e.extname)
                FROM pg_catalog.pg_extension AS e
                JOIN pg_catalog.pg_namespace AS n ON n.oid = e.extnamespace
                WHERE e.extname IN ('pg_trgm', 'fuzzystrmatch')
                """,
                Cancellation));
        Assert.Equal(
            "catalog_imports.job_id,catalog_pricing_refreshes.job_id,catalog_refresh_signal_evaluations.snapshot_job_id",
            await fixture.ScalarAdminAsync<string>(
                """
                SELECT string_agg(c.relname || '.' || a.attname, ',' ORDER BY c.relname)
                FROM pg_catalog.pg_constraint AS k
                JOIN pg_catalog.pg_class AS c ON c.oid = k.conrelid
                JOIN pg_catalog.pg_attribute AS a ON a.attrelid = k.conrelid AND a.attnum = k.conkey[1]
                WHERE k.contype = 'f' AND k.confrelid = 'grimoire_operations.jobs'::regclass
                """,
                Cancellation));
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

    /// <summary>
    /// A marked database with none of the six tables gets them on the next run; another
    /// relation already holding the name of an index the create would add is refused by
    /// the read-only preflight, so nothing changes.
    /// </summary>
    [Theory]
    [InlineData("catalog_imports_started_at_index")]
    [InlineData("catalog_refresh_signal_evaluations_snapshot_job_id_index")]
    public async Task AnIndexNameHeldByAnotherRelationIsRefusedBeforeAnyChange(string name)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await DropCatalogAsync();
        await fixture.ExecuteMigratorAsync($"CREATE SEQUENCE public.{name};", Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.NameCollisionReason, CatalogShapeStep.NameCollisionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));

        await fixture.ExecuteMigratorAsync($"DROP SEQUENCE public.{name};", Cancellation);
        await fixture.MigrateAsync(Cancellation);
        Assert.True((await CompareAsync()).Matches);
        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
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
        await fixture.ExecuteMigratorAsync(typeSql, Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.NameCollisionReason, CatalogShapeStep.TypeCollisionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>
    /// A missing extension that the migration role cannot install, because it lacks
    /// <c>CREATE</c> on the database, refuses the run in its read-only preflight: nothing
    /// changes, and no platform schema or marker is created.
    /// </summary>
    [Fact]
    public async Task AMissingExtensionTheMigrationRoleCannotInstallIsRefusedBeforeAnyChange()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteAdminAsync(
            $"REVOKE CREATE ON DATABASE {PostgreSqlFixture.DatabaseName} FROM {PostgreSqlFixture.MigratorRole};",
            Cancellation);
        Assert.Equal(
            0L,
            await fixture.ScalarAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_extension WHERE extname IN ('pg_trgm', 'fuzzystrmatch')",
                Cancellation));
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.ExtensionPrivilegeReason, CatalogShapeStep.ExtensionObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        Assert.Equal(
            0L,
            await fixture.ScalarAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname = 'grimoire_platform'",
                Cancellation));
    }

    /// <summary>A database whose tables match but which lacks <c>fuzzystrmatch</c> gains it on verify.</summary>
    [Fact]
    public async Task AMissingExtensionIsInstalledOnVerify()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync("DROP EXTENSION fuzzystrmatch;", Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal(
            1L,
            await fixture.ScalarAdminAsync<long>(
                "SELECT count(*) FROM pg_catalog.pg_extension WHERE extname = 'fuzzystrmatch'",
                Cancellation));
        Assert.True((await CompareAsync()).Matches);
    }

    /// <summary>A verify run restamps an older or missing row.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AVerifyRunRestampsAnOlderOrMissingRow(bool deleteRow)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.SetCatalogShapeVersionAsMigratorAsync(deleteRow ? null : "v0", Cancellation);

        await fixture.MigrateAsync(Cancellation);

        Assert.Equal("v1", (await ReadShapeRowAsync())!.Value.Version);
    }

    // Refusals by object class, before any change.

    public static TheoryData<string, string> Mismatches() => new()
    {
        // A partial set: five of the six tables.
        { "DROP TABLE public.catalog_refresh_signal_evaluations;", "table" },
        { "ALTER TABLE public.catalog_sets ENABLE ROW LEVEL SECURITY;", "table" },
        { "ALTER TABLE public.catalog_sets ADD COLUMN extra text;", "column" },
        { "ALTER TABLE public.catalog_sets ALTER COLUMN name DROP NOT NULL;", "column" },
        { "CREATE INDEX catalog_sets_extra_index ON public.catalog_sets (name);", "index" },
        { "DROP INDEX public.catalog_imports_job_id_index;", "index" },
        { "ALTER TABLE public.catalog_sets ADD CONSTRAINT catalog_sets_extra_check CHECK (code <> '');", "constraint" },
        { "ALTER TABLE public.catalog_imports DROP CONSTRAINT catalog_imports_job_id_fkey;", "constraint" },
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
        await fixture.ExecuteMigratorAsync(SentinelSetSql, Cancellation);
        if (tamperSql.StartsWith(AsAdministrator, StringComparison.Ordinal))
        {
            await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        }
        else
        {
            await fixture.ExecuteMigratorAsync(tamperSql, Cancellation);
        }

        var before = await fixture.DumpDatabaseAsync(Cancellation);
        using var logs = new TestLogCollectorProvider();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation, logs: logs));

        Assert.Equal((CatalogShapeStep.ShapeMismatchReason, objectClass), (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));

        // Diagnose a catalog shape refusal: one structured event names the differing object
        // class and the expected manifest version, and no event carries row data or a
        // connection detail.
        var diagnosed = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1210);
        Assert.Equal(
            ("CatalogShapeRefused", CatalogShapeStep.ShapeMismatchReason, objectClass, CatalogShape.ManifestVersion),
            (diagnosed.EventId.Name, diagnosed.Properties["reason"] as string, diagnosed.Properties["objectClass"] as string, diagnosed.Properties["manifestVersion"] as string));
        Assert.Equal("v1", diagnosed.Properties["manifestVersion"] as string);
        var connection = new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString);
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
    /// A catalog table on an unmarked database is refused by the guard before platform
    /// migrations or any step run.
    /// </summary>
    [Fact]
    public async Task ACatalogTableOnAnUnmarkedDatabaseIsRefusedBeforeAnyChange()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.ExecuteMigratorAsync("CREATE TABLE public.catalog_sets (code text PRIMARY KEY);", Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(DatabaseRefusalReasons.UnmarkedPublicSchema, refusal.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    [Fact]
    public async Task ACatalogTableTheMigrationRoleDoesNotOwnIsRefusedAsOwnership()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteAdminAsync("ALTER TABLE public.catalog_prints OWNER TO CURRENT_USER;", Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Equal(
            (CatalogShapeStep.OwnershipReason, CatalogShapeStep.OwnershipObjectClass),
            (refusal.Reason, refusal.ObjectClass));
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    [Fact]
    public async Task TheCatalogStepRunsAfterTheOperationsStep()
    {
        await using var services = ServerServices.Create(RuntimeMode.Migrate, fixture.ServerSettings());
        var steps = services.GetServices<IMigrationStep>().OrderBy(static step => step.Order).ToList();

        // The collection shape step (750) follows it, because cards references catalog_prints.
        var catalog = Assert.Single(steps, static step => step is CatalogShapeStep);
        var index = steps.IndexOf(catalog);
        Assert.Equal(MigrationStepOrder.CatalogShape, catalog.Order);
        Assert.Equal(700, MigrationStepOrder.CatalogShape);
        Assert.Equal(MigrationStepOrder.OperationsMigrations, steps[index - 1].Order);
        Assert.Equal(MigrationStepOrder.CollectionShape, steps[index + 1].Order);
    }

    // Grants and facts.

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

        await using var connection = new NpgsqlConnection(fixture.WebConnectionString);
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
                     "INSERT INTO grimoire_platform.shape_versions (shape, manifest_version, stamped_at) VALUES ('web', 'v0', now())",
                     "UPDATE grimoire_platform.shape_versions SET manifest_version = 'v0'",
                     "DELETE FROM grimoire_platform.shape_versions"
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
        { "GRANT INSERT ON TABLE grimoire_platform.shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT UPDATE ON TABLE grimoire_platform.shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT DELETE ON TABLE grimoire_platform.shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT TRUNCATE ON TABLE grimoire_platform.shape_versions TO PUBLIC;", "it can write the shape-version record" },
        { "GRANT CREATE ON SCHEMA public TO PUBLIC;", "it can create objects in the public schema" },
        { $"GRANT CREATE ON DATABASE {PostgreSqlFixture.DatabaseName} TO PUBLIC;", "it can create schemas in the database" },
        {
            $"DROP ROLE IF EXISTS catalog_fact_group; CREATE ROLE catalog_fact_group NOLOGIN; GRANT catalog_fact_group TO {PostgreSqlFixture.WebRole};",
            "it is a member of a role"
        },
        {
            $"CREATE TABLE public.web_owned (id integer); ALTER TABLE public.web_owned OWNER TO {PostgreSqlFixture.WebRole};",
            "it owns the public schema or an object in it"
        },
        {
            $"CREATE FUNCTION public.web_owned() RETURNS integer LANGUAGE sql AS 'SELECT 1'; ALTER FUNCTION public.web_owned() OWNER TO {PostgreSqlFixture.WebRole};",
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
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.WebRole));
        await fixture.ExecuteAdminAsync(
            $"REVOKE DELETE ON TABLE public.catalog_oracle_cards FROM {PostgreSqlFixture.WebRole};",
            Cancellation);
        await fixture.ExecuteAdminAsync(tamperSql, Cancellation);
        var before = await fixture.CaptureSecuritySnapshotAsync(Cancellation);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.MigrateAsync(Cancellation));

        Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        Assert.Equal(before, await fixture.CaptureSecuritySnapshotAsync(Cancellation));
        Assert.False(await fixture.ScalarAdminAsync<bool>(
            $"SELECT has_table_privilege('{PostgreSqlFixture.WebRole}', 'public.catalog_oracle_cards', 'DELETE')",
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
        await fixture.ExecuteAdminAsync(
            $"""
            REVOKE TEMPORARY ON DATABASE {PostgreSqlFixture.DatabaseName} FROM {PostgreSqlFixture.WebRole};
            REVOKE DELETE ON TABLE public.catalog_oracle_cards FROM {PostgreSqlFixture.WebRole};
            REVOKE SELECT ON TABLE grimoire_platform.shape_versions FROM {PostgreSqlFixture.WebRole};
            """,
            Cancellation);

        var violations = await ViolationsAsync(PostgreSqlFixture.WebRole);

        Assert.Equal(
            [
                "it lacks SELECT on the shape-version record",
                "it lacks TEMPORARY on the database",
                "it lacks SELECT, INSERT, UPDATE, or DELETE on a catalog table"
            ],
            violations);

        // The next migrate restores every grant.
        await fixture.MigrateAsync(Cancellation);
        Assert.Empty(await ViolationsAsync(PostgreSqlFixture.WebRole));
    }

    // Manifest.

    [Fact]
    public void TheManifestDeclaresV1WithTheJobLinks()
    {
        var manifest = CatalogShape.Manifest;

        Assert.Equal("v1", manifest.Version);
        Assert.Equal(CatalogShape.QualifiedTableNames, manifest.Shape.QualifiedTableNames);
        Assert.Equal(["fuzzystrmatch", "pg_trgm"], manifest.Shape.ExtensionNames);
        var jobLinks = manifest.Shape.Constraints
            .Where(static key => key.ReferencedSchema == "grimoire_operations")
            .ToList();
        Assert.Equal(
            ["catalog_imports_job_id_fkey", "catalog_pricing_refreshes_job_id_fkey", "catalog_refresh_signal_evaluations_snapshot_job_id_fkey"],
            jobLinks.Select(static key => key.Name).Order(StringComparer.Ordinal));
        Assert.All(jobLinks, static key => Assert.Equal(("jobs", "n"), (key.ReferencedTable, key.OnDelete)));
    }

    public static TheoryData<string> InvalidManifestEdits() =>
    [
        "duplicateColumn",
        "columnOutsideTables",
        "noTables"
    ];

    [Theory]
    [MemberData(nameof(InvalidManifestEdits))]
    public void AnInvalidManifestIsRejected(string edit)
    {
        var document = JsonNode.Parse(ManifestText())!.AsObject();
        switch (edit)
        {
            case "duplicateColumn":
                document["columns"]!.AsArray().Add(document["columns"]![0]!.DeepClone());
                break;
            case "columnOutsideTables":
                var column = document["columns"]![0]!.DeepClone();
                column["table"] = "catalog_extra";
                document["columns"]!.AsArray().Add(column);
                break;
            default:
                document["tables"] = new JsonArray();
                break;
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(document.ToJsonString()));
        Assert.Throws<InvalidOperationException>(() => SchemaManifest.Parse(stream));
    }

    [Fact]
    public void TheUneditedManifestParses()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(ManifestText()));
        Assert.Equal("v1", SchemaManifest.Parse(stream).Version);
    }

    // Helpers.

    /// <summary>
    /// Drops the six tables and <c>cards</c>, which references them, with both shape rows,
    /// as the migration role, so the next run creates both shapes.
    /// </summary>
    private Task DropCatalogAsync()
    {
        return fixture.ExecuteMigratorAsync(
            $"DROP TABLE public.cards, {string.Join(", ", DeckShape.QualifiedTableNames)}, {string.Join(", ", CatalogShape.QualifiedTableNames)} CASCADE; " +
            "DELETE FROM grimoire_platform.shape_versions WHERE shape IN ('catalog', 'collection', 'decks');",
            Cancellation);
    }

    private async Task<(string Version, DateTime StampedAt)?> ReadShapeRowAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        await using var command = new NpgsqlCommand(
            "SELECT manifest_version, stamped_at FROM grimoire_platform.shape_versions WHERE shape = 'catalog'",
            connection);
        await using var reader = await command.ExecuteReaderAsync(Cancellation);
        if (!await reader.ReadAsync(Cancellation))
        {
            return null;
        }

        return (reader.GetString(0), reader.GetDateTime(1));
    }

    private async Task<SchemaComparison> CompareAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        return await CatalogShape.CompareAsync(new ReadOnlyStatementExecutor(connection, null), assumeExtensionsInstalled: false, Cancellation);
    }

    /// <summary>The catalog tables' projected shape lines, for a no-change comparison.</summary>
    private async Task<string> DumpCatalogAsync()
    {
        await using var connection = new NpgsqlConnection(fixture.AdminConnectionString);
        await connection.OpenAsync(Cancellation);
        var snapshot = await SchemaProjection.ReadAsync(
            new ReadOnlyStatementExecutor(connection, null),
            CatalogShape.QualifiedTableNames,
            ["fuzzystrmatch", "pg_trgm"],
            Cancellation);
        return string.Join('\n', snapshot.CanonicalLines().Order(StringComparer.Ordinal));
    }

    /// <summary>Every platform and catalog fact the web role violates, in evaluation order.</summary>
    private async Task<IReadOnlyList<string>> ViolationsAsync(string role)
    {
        var facts = PlatformMigrationRunner.PlatformFacts([.. CatalogShape.QualifiedTableNames, .. DeckShape.QualifiedTableNames, .. AnalyticsShape.QualifiedTableNames, .. RulesShape.QualifiedTableNames, .. RulesTextShape.QualifiedTableNames, "public.cards", "public.users", "public.external_identities"])
            .Concat(new CatalogShapeStep(NullLogger<CatalogShapeStep>.Instance).PrivilegeFacts);
        await using var connection = new NpgsqlConnection(fixture.MigratorConnectionString);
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

    private static string ManifestText()
    {
        var assembly = typeof(CatalogShapeStep).Assembly;
        var name = assembly.GetManifestResourceNames().Single(static resource => resource.EndsWith(".CatalogShape.v1.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
