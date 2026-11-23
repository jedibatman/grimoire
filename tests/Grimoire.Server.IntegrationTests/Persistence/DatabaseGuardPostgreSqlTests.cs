using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The database guard, the identity shape step, the marker, and the re-stamp, run through
/// the production <c>migrate</c>, one-shot, and web readiness registrations against a
/// real PostgreSQL 16 server.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class DatabaseGuardPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Bystander = "guard_bystander";
    private const string BystanderPassword = "guard-bystander-test-password";

    private const string PublicRelationsSql = """
        SELECT count(*)
        FROM pg_catalog.pg_class AS relation
        JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
        WHERE namespace.nspname = 'public'
          AND relation.relkind IN ('r', 'p', 'v', 'm', 'S', 'f')
        """;

    [Fact]
    public async Task CreateOnAnEmptyDatabaseBuildsTheShapeAndStampsAndRerunVerifiesWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(cancellationToken, logs: logs);

        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var marker = await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(identity, marker.Identity);
        Assert.Equal(IdentityShape.ManifestVersion, marker.ManifestVersion);
        Assert.Equal("v1", marker.ManifestVersion);
        Assert.Equal(
            0L,
            await fixture.ScalarTargetAdminAsync<long>(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'grimoire_platform'
                  AND table_name IN ('database_marker', 'shape_versions')
                  AND column_name = 'origin'
                """,
                cancellationToken));

        var comparison = await CompareShapeAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.True(comparison.Matches, comparison.MismatchedObjectClass);
        Assert.Equal(IdentityShape.ExpectedFingerprint, comparison.ObservedFingerprint);
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1208 && entry.SearchableText.Contains("outcome=created", StringComparison.Ordinal));

        // A matching rerun verifies: no DDL, no new marker, no change at all.
        var before = await fixture.DumpTargetAsync(cancellationToken);
        var rerunLogs = new TestLogCollectorProvider();
        await fixture.MigrateAsync(cancellationToken, logs: rerunLogs);

        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
        Assert.DoesNotContain(rerunLogs.Entries, static entry => entry.EventId.Id == 1208);
        var credentials = Assert.Single(rerunLogs.Entries, static entry => entry.EventId.Id == 1209);
        Assert.Equal(0, credentials.Properties["provisioned"]);
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken)).State);
    }

    /// <summary>
    /// An unmarked database whose <c>public</c> schema holds any relation, including one
    /// built with Phoenix's table names, is refused by every mode that opens it, and none
    /// of them writes anything.
    /// </summary>
    [Theory]
    [InlineData("CREATE TABLE public.notes (id integer);")]
    [InlineData("CREATE SEQUENCE public.counter;")]
    [InlineData("CREATE VIEW public.answer AS SELECT 1 AS value;")]
    [InlineData("CREATE MATERIALIZED VIEW public.answer AS SELECT 1 AS value;")]
    [InlineData("CREATE TABLE public.events (id integer) PARTITION BY RANGE (id);")]
    [InlineData(
        "CREATE EXTENSION IF NOT EXISTS citext; " +
        "CREATE TABLE public.schema_migrations (version bigint PRIMARY KEY, inserted_at timestamp(0)); " +
        "CREATE TABLE public.users (id bigserial PRIMARY KEY, email citext NOT NULL); " +
        "CREATE TABLE public.users_tokens (id bigserial PRIMARY KEY, user_id bigint REFERENCES public.users (id)); " +
        "CREATE TABLE public.oauth_clients (id uuid PRIMARY KEY); " +
        "CREATE TABLE public.cards (id bigserial PRIMARY KEY);")]
    public async Task UnmarkedPublicSchemaWithARelationIsRefusedByEveryModeWithoutChanges(string relationSql)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.ExecuteTargetMigratorAsync(relationSql, cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var migrate = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.UnmarkedPublicSchema, migrate.Reason);
        Assert.Equal("unmarked_public_schema", migrate.Reason);
        Assert.Equal("public_schema", migrate.ObjectClass);

        var promote = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.CreateGuardedAsync(fixture.TargetSettings(), cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.UnmarkedPublicSchema, promote.Reason);

        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.UnmarkedPublicSchema, web.Reason);

        var restamp = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(async () =>
            await fixture.MigrateAsync(
                cancellationToken,
                Restamp(await fixture.ReadTargetIdentityAsync(cancellationToken))));
        Assert.Equal(TargetDatabaseRefusalReasons.RestampMarkerMissing, restamp.Reason);

        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// A superuser migration role is refused before any DDL or DML, so a misconfigured
    /// run against another server's superuser creates nothing there. A superuser session
    /// that has assumed the migration role is refused too: it could reset the role.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuperuserMigrationRoleIsRefusedWithoutChanges(bool assumesTheMigrationRole)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var settings = fixture.TargetSettings();
        var admin = new NpgsqlConnectionStringBuilder(fixture.TargetAdminConnectionString);
        if (assumesTheMigrationRole)
        {
            admin.Options = $"-c role={PostgreSqlFixture.TargetMigrator}";
        }

        settings["ConnectionStrings:PlatformMigrations"] = admin.ConnectionString;
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.MigrationRoleSuperuser, refusal.Reason);
        Assert.Equal("migration_role_superuser", refusal.Reason);
        Assert.Equal("role", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM pg_catalog.pg_namespace WHERE nspname LIKE 'grimoire_%'",
            cancellationToken));
    }

    /// <summary>
    /// A first run interrupted inside the identity step (here, a standalone type already
    /// holds the <c>users</c> name, so the create fails part way) rolls back the identity
    /// tables with the marker: <c>public</c> keeps no relation, the database stays
    /// unmarked and pending, and a later run creates everything.
    /// </summary>
    [Fact]
    public async Task InterruptedFirstRunLeavesNoUnmarkedRelation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.ExecuteTargetMigratorAsync("CREATE TYPE public.users AS ENUM ('placeholder');", cancellationToken);

        await Assert.ThrowsAnyAsync<PostgresException>(() => fixture.MigrateAsync(cancellationToken));

        Assert.Equal(0L, await fixture.ScalarTargetAdminAsync<long>(PublicRelationsSql, cancellationToken));
        Assert.Null(await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken));
        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);
        // The platform migrations committed on their own, but the web role holds no grant yet.
        Assert.Equal(TargetReadinessState.Pending, web.State);
        Assert.Equal(TargetReadinessMonitor.ObjectsPendingReason, web.Reason);

        await fixture.ExecuteTargetMigratorAsync("DROP TYPE public.users;", cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        Assert.NotNull(await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken));
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken)).State);
    }

    /// <summary>
    /// The identity step re-checks <c>public</c> inside its create transaction: a relation
    /// that appeared after the guard's check refuses the create, and nothing is created or
    /// stamped.
    /// </summary>
    [Fact]
    public async Task IdentityCreateRefusesARelationThatAppearedAfterTheGuard()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.ExecuteTargetMigratorAsync("CREATE SEQUENCE public.late_arrival;", cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(fixture.TargetMigratorConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        var identity = await TargetDatabaseIdentity.TryReadAsync(connection, null, cancellationToken);
        var run = new TargetMigrationRun(connection, identity!, null, TargetMigrationIntent.Create);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            new IdentityShapeStep().RunAsync(run, cancellationToken));

        Assert.Equal(
            (TargetDatabaseRefusalReasons.UnmarkedPublicSchema, "public_schema"),
            (refusal.Reason, refusal.ObjectClass));
        Assert.False(run.MarkerStamped);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// After a create, drift in an identity table refuses the next <c>migrate</c> with the
    /// mismatched object class and leaves the database unchanged.
    /// </summary>
    [Theory]
    [InlineData("ALTER TABLE public.users ADD COLUMN nickname text;", "column")]
    [InlineData("CREATE INDEX users_admin_email_index ON public.users (email) WHERE is_admin;", "index")]
    [InlineData("CREATE INDEX users_lower_email_index ON public.users (lower(email::text));", "index")]
    [InlineData(
        "CREATE FUNCTION public.users_noop() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN NEW; END$$; " +
        "CREATE TRIGGER users_noop BEFORE UPDATE ON public.users FOR EACH ROW EXECUTE FUNCTION public.users_noop();",
        "trigger")]
    [InlineData("CREATE POLICY users_everyone ON public.external_identities USING (true);", "policy")]
    [InlineData("DROP TABLE public.external_identities;", "table")]
    [InlineData("ALTER TABLE public.users ADD CONSTRAINT users_email_not_blank CHECK (email::text <> '');", "constraint")]
    [InlineData(
        "ALTER TABLE public.external_identities DROP CONSTRAINT external_identities_user_id_fkey; " +
        "ALTER TABLE public.external_identities ADD CONSTRAINT external_identities_user_id_fkey " +
        "FOREIGN KEY (user_id) REFERENCES public.users (id) ON DELETE RESTRICT;",
        "constraint")]
    [InlineData("ALTER TABLE public.users ALTER COLUMN product_tier SET DEFAULT 'premium';", "column")]
    [InlineData("ALTER TABLE public.external_identities ALTER COLUMN claims DROP NOT NULL;", "column")]
    [InlineData("CREATE RULE users_keep AS ON DELETE TO public.users DO INSTEAD NOTHING;", "rule")]
    public async Task DriftedOrPartialIdentityShapeIsRefusedWithoutChanges(string driftSql, string objectClass)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(driftSql, cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.IdentityShapeMismatch, refusal.Reason);
        Assert.Equal(objectClass, refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        // Web refuses the same database at startup; it does not wait as pending.
        await AssertWebStartupRefusedAsync(
            fixture.TargetSettings(),
            TargetDatabaseRefusalReasons.IdentityShapeMismatch,
            cancellationToken);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// A marker that records another manifest version refuses <c>migrate</c> in step 1,
    /// before platform migrations or a Data Protection key, and refuses web startup.
    /// </summary>
    [Fact]
    public async Task MarkerWithAnotherManifestVersionIsRefusedByMigrateAndWebWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            """
            UPDATE grimoire_platform.database_marker SET manifest_version = 'v0';
            DELETE FROM grimoire_platform.data_protection_keys;
            """,
            cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.MarkerVersionUnsupported, refusal.Reason);
        Assert.Equal("marker", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        var web = await AssertWebStartupRefusedAsync(
            fixture.TargetSettings(),
            TargetDatabaseRefusalReasons.MarkerVersionUnsupported,
            cancellationToken);
        Assert.Equal("marker", web.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// A column-level write privilege on a table web may only read trips the fact check,
    /// whether it reaches the web role through PUBLIC or through a role it belongs to,
    /// as does a table-level TRIGGER grant.
    /// </summary>
    [Theory]
    [InlineData(
        "GRANT INSERT (\"MigrationId\") ON TABLE grimoire_platform.__ef_migrations_history TO PUBLIC;",
        "it can write the migration history")]
    [InlineData(
        "GRANT UPDATE (status) ON TABLE grimoire_identity.credentials TO {group}; GRANT {group} TO {web};",
        "it can write credentials, the client or scope store, or the identity migration history")]
    [InlineData(
        "GRANT TRIGGER ON TABLE grimoire_platform.database_marker TO {group}; GRANT {group} TO {web};",
        "it can write the database marker")]
    public async Task ColumnOrTriggerGrantThroughPublicOrAMemberRoleTripsTheFactCheck(
        string grantSql,
        string violation)
    {
        const string group = "guard_column_writers";
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            $"DROP ROLE IF EXISTS {group}; CREATE ROLE {group} NOLOGIN;",
            cancellationToken);
        try
        {
            await fixture.ExecuteTargetAdminAsync(
                grantSql.Replace("{group}", group, StringComparison.Ordinal)
                    .Replace("{web}", PostgreSqlFixture.TargetWeb, StringComparison.Ordinal),
                cancellationToken);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fixture.MigrateAsync(cancellationToken));

            Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            await fixture.ExecuteTargetAdminAsync(
                $"DROP OWNED BY {group}; DROP ROLE IF EXISTS {group};",
                cancellationToken);
        }
    }

    /// <summary>
    /// The web role must hold nothing on a <c>public</c> table no feature owns, even
    /// through <c>PUBLIC</c>.
    /// </summary>
    [Fact]
    public async Task PublicGrantOnAnUnownedPublicTableTripsTheFactCheck()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            "CREATE TABLE public.notes (id integer); GRANT SELECT ON TABLE public.notes TO PUBLIC;",
            cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Contains("it holds a privilege on an unowned public table", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A re-stamp of a restored copy whose shape drifted is refused before the run would
    /// create the missing Data Protection key.
    /// </summary>
    [Fact]
    public async Task RestampOfADriftedRestoredCopyIsRefusedBeforeAnyChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var original = await fixture.ReadTargetIdentityAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            """
            ALTER TABLE public.users ADD COLUMN nickname text;
            DELETE FROM grimoire_platform.data_protection_keys;
            """,
            cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var restored = new TargetDatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredTargetDatabase);
        var before = await fixture.DumpRestoredTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored)));

        Assert.Equal(TargetDatabaseRefusalReasons.IdentityShapeMismatch, refusal.Reason);
        Assert.Equal("column", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpRestoredTargetAsync(cancellationToken));
    }

    /// <summary>
    /// A copy under a new name (a restore) is refused until an explicit re-stamp, which
    /// records the previous identity and reruns the grants.
    /// </summary>
    [Fact]
    public async Task RestoredCopyIsRefusedUntilRestamped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var original = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var migratorConnection = settings["ConnectionStrings:PlatformMigrations"]!;
        var restored = new TargetDatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredTargetDatabase);
        var before = await fixture.DumpRestoredTargetAsync(cancellationToken);

        var mismatch = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, mismatch.Reason);

        var web = await CheckWebReadinessAsync(settings, cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, web.Reason);

        var wrongName = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.MigrateAsync(settings, cancellationToken, Restamp(original)));
        Assert.Equal(TargetDatabaseRefusalReasons.RestampIdentityMismatch, wrongName.Reason);
        Assert.Equal(before, await fixture.DumpRestoredTargetAsync(cancellationToken));

        var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored), logs);

        var marker = await ReadMarkerAsync(migratorConnection, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(restored, marker.Identity);
        Assert.Equal(
            [original.SystemIdentifier, original.Database],
            await ReadPreviousIdentityAsync(migratorConnection, cancellationToken));
        Assert.Contains(logs.Entries, static entry => entry.EventId.Id == 1202);
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1208 && entry.SearchableText.Contains("outcome=restamped", StringComparison.Ordinal));

        // The re-stamped copy now verifies and opens.
        await TargetServices.MigrateAsync(settings, cancellationToken);
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(settings, cancellationToken)).State);

        // The original keeps its own marker and still verifies.
        await fixture.MigrateAsync(cancellationToken);
    }

    /// <summary>
    /// While another session is connected to the restored copy the re-stamp is refused and
    /// changes nothing, and it succeeds once that session is gone.
    /// </summary>
    [Fact]
    public async Task RestampIsRefusedWhileAnotherSessionIsConnected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var original = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var restored = new TargetDatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredTargetDatabase);
        var before = await fixture.DumpRestoredTargetAsync(cancellationToken);

        // A web process still connected to the copy, as the web role, unpooled so that
        // closing it ends the session.
        var webConnection = new NpgsqlConnectionStringBuilder(settings["ConnectionStrings:Platform"]) { Pooling = false };
        await using (var web = new NpgsqlConnection(webConnection.ConnectionString))
        {
            await web.OpenAsync(cancellationToken);

            var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
                TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored)));

            Assert.Equal(TargetDatabaseRefusalReasons.DatabaseBusy, refusal.Reason);
            Assert.Equal("session", refusal.ObjectClass);
        }

        Assert.Equal(before, await fixture.DumpRestoredTargetAsync(cancellationToken));

        await TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored));
        var marker = await ReadMarkerAsync(settings["ConnectionStrings:PlatformMigrations"]!, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(restored, marker.Identity);
    }

    /// <summary>
    /// The re-stamp session check counts sessions the migration role cannot see as busy,
    /// and ignores a non-client backend whose type it can see (a walsender).
    /// </summary>
    [Fact]
    public async Task RestampSessionCheckFailsClosedOnHiddenSessionsAndIgnoresNonClientBackends()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);

        // An unrelated role whose backend the migration role cannot inspect.
        await fixture.ExecuteTargetAdminAsync(
            $"""
            DROP ROLE IF EXISTS {Bystander};
            CREATE ROLE {Bystander} LOGIN PASSWORD '{BystanderPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            GRANT CONNECT ON DATABASE {PostgreSqlFixture.TargetDatabase} TO {Bystander};
            """,
            cancellationToken);
        try
        {
            var before = await fixture.DumpTargetAsync(cancellationToken);
            await using (var bystander = new NpgsqlConnection(
                fixture.BuildTargetConnectionString(Bystander, BystanderPassword)))
            {
                await bystander.OpenAsync(cancellationToken);

                var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
                    fixture.MigrateAsync(cancellationToken, Restamp(identity)));

                Assert.Equal(TargetDatabaseRefusalReasons.DatabaseBusy, refusal.Reason);
            }

            Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
        }
        finally
        {
            await fixture.ExecuteTargetAdminAsync(
                $"REVOKE ALL ON DATABASE {PostgreSqlFixture.TargetDatabase} FROM {Bystander}; DROP ROLE IF EXISTS {Bystander};",
                cancellationToken);
        }

        await using (await fixture.ConnectTargetWalSenderAsync(cancellationToken))
        {
            await fixture.MigrateAsync(cancellationToken, Restamp(identity));
        }
    }

    /// <summary>
    /// A dump restored onto another server keeps its database name but carries the other
    /// server's identity in its marker. Web, a one-shot writer, and a plain <c>migrate</c>
    /// refuse it, a re-stamp naming the dumped identity is refused, and a re-stamp naming
    /// this server's identity records it.
    /// </summary>
    [Fact]
    public async Task DatabaseRestoredFromAnotherServerIsRefusedUntilRestamped()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var current = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var dumped = new TargetDatabaseIdentity("1" + current.SystemIdentifier, current.Database);
        await fixture.ExecuteTargetAdminAsync(
            $"UPDATE grimoire_platform.database_marker SET server_identity = '{dumped.SystemIdentifier}';",
            cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var plain = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, plain.Reason);
        Assert.Equal("marker_mismatch", plain.Reason);

        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, web.Reason);

        var promote = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(async () =>
        {
            await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());
            await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
        });
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, promote.Reason);

        var wrongServer = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(dumped)));
        Assert.Equal(TargetDatabaseRefusalReasons.RestampIdentityMismatch, wrongServer.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken, Restamp(current));

        var marker = await ReadMarkerAsync(fixture.TargetMigratorConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(current, marker.Identity);
        Assert.Equal(
            [dumped.SystemIdentifier, dumped.Database],
            await ReadPreviousIdentityAsync(fixture.TargetMigratorConnectionString, cancellationToken));
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken)).State);
    }

    /// <summary>
    /// The worker follows the web policy: it waits as pending on an empty unmarked
    /// database, opens once <c>migrate</c> stamps a marker for this server and database,
    /// and is refused by a marker naming another server. It never writes.
    /// </summary>
    [Fact]
    public async Task WorkerFollowsTheWebPolicyAgainstTheMarker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Assert.Equal(TargetGuardPolicy.Web, TargetDatabaseGuardModes.PolicyFor(TargetRuntimeMode.Worker));
        await fixture.ResetAsync(cancellationToken);
        var unmarked = await fixture.DumpTargetAsync(cancellationToken);

        await using (var services = TargetServices.Create(TargetRuntimeMode.Worker, fixture.TargetSettings()))
        {
            var pending = await services.GetRequiredService<TargetReadinessMonitor>().CheckNowAsync(cancellationToken);
            Assert.Equal(TargetReadinessState.Pending, pending.State);
            Assert.Equal(TargetDatabaseGuard.MarkerMissingPendingReason, pending.Reason);
            Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        }

        Assert.Equal(unmarked, await fixture.DumpTargetAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Open, (await CheckReadinessAsync(TargetRuntimeMode.Worker, cancellationToken)).State);

        var current = await fixture.ReadTargetIdentityAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync(
            $"UPDATE grimoire_platform.database_marker SET server_identity = '1{current.SystemIdentifier}';",
            cancellationToken);
        var mismatched = await fixture.DumpTargetAsync(cancellationToken);

        var refused = await CheckReadinessAsync(TargetRuntimeMode.Worker, cancellationToken);

        Assert.Equal(TargetReadinessState.Refused, refused.State);
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, refused.Reason);
        Assert.Equal(mismatched, await fixture.DumpTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task RestampWithoutAMarkerIsRefusedWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var missing = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(identity)));

        Assert.Equal(TargetDatabaseRefusalReasons.RestampMarkerMissing, missing.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>Each marked-writer one-shot mode refuses an unmarked database before writing.</summary>
    [Theory]
    [InlineData(TargetRuntimeMode.PromoteAdmin)]
    [InlineData(TargetRuntimeMode.CatalogBootstrap)]
    [InlineData(TargetRuntimeMode.CatalogSync)]
    [InlineData(TargetRuntimeMode.Jobs)]
    public async Task WritingOneShotModeIsRefusedWithoutAMarker(TargetRuntimeMode mode)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);
        Assert.Equal(TargetGuardPolicy.MarkedWriter, TargetDatabaseGuardModes.PolicyFor(mode));

        await using var services = TargetServices.Create(mode, fixture.TargetSettings());
        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMissing, refusal.Reason);
        Assert.Equal("marker_missing", refusal.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// The preflight prints exactly <c>&lt;server-identity&gt;:&lt;database&gt;</c> and
    /// writes nothing, on an empty database and on a restored copy.
    /// </summary>
    [Fact]
    public async Task PreflightPrintsOnlyTheIdentityAndWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        using (var output = new StringWriter())
        {
            var printed = await TargetIdentityPreflight.RunAsync(
                fixture.TargetMigratorConnectionString,
                output,
                cancellationToken);

            Assert.Equal(identity, printed);
            Assert.Equal(identity.Value + output.NewLine, output.ToString());
        }

        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var restoredBefore = await fixture.DumpRestoredTargetAsync(cancellationToken);
        using (var output = new StringWriter())
        {
            await TargetIdentityPreflight.RunAsync(
                settings["ConnectionStrings:PlatformMigrations"]!,
                output,
                cancellationToken);

            Assert.Equal(
                $"{identity.SystemIdentifier}:{PostgreSqlFixture.RestoredTargetDatabase}{output.NewLine}",
                output.ToString());
        }

        Assert.Equal(restoredBefore, await fixture.DumpRestoredTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task UnreadableServerIdentityFailsClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);

        // Function privileges live in the database's own catalog, so the per-test reset
        // restores the default.
        await fixture.ExecuteTargetAdminAsync(
            "REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;",
            cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var migrate = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        var preflight = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetIdentityPreflight.RunAsync(
                fixture.TargetMigratorConnectionString,
                TextWriter.Null,
                cancellationToken));
        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);

        Assert.Equal(TargetDatabaseRefusalReasons.IdentityUnreadable, migrate.Reason);
        Assert.Equal(TargetDatabaseRefusalReasons.IdentityUnreadable, preflight.Reason);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.IdentityUnreadable, web.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    private static TargetMigrationArguments Restamp(TargetDatabaseIdentity identity)
    {
        return new TargetMigrationArguments(false, identity);
    }

    /// <summary>One web readiness pass, as the web process's monitor runs it.</summary>
    private static async Task<TargetReadinessSnapshot> CheckWebReadinessAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, settings);
        return await services
            .GetRequiredService<TargetReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }

    /// <summary>One readiness pass of <paramref name="mode"/>, as its process's monitor runs it.</summary>
    private async Task<TargetReadinessSnapshot> CheckReadinessAsync(
        TargetRuntimeMode mode,
        CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(mode, fixture.TargetSettings());
        return await services
            .GetRequiredService<TargetReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }

    /// <summary>
    /// Web startup as the host runs it: the monitor's first pass throws a refusal, which
    /// fails host start and exits non-zero, instead of starting not-ready.
    /// </summary>
    private static async Task<TargetDatabaseRefusedException> AssertWebStartupRefusedAsync(
        IReadOnlyDictionary<string, string?> settings,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, settings);
        var monitor = services.GetRequiredService<TargetReadinessMonitor>();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            monitor.StartAsync(cancellationToken));

        Assert.Equal(reason, refusal.Reason);
        Assert.Equal(TargetReadinessState.Refused, monitor.Current.State);
        Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        return refusal;
    }

    private static async Task<TargetDatabaseMarkerState?> ReadMarkerAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return await TargetDatabaseMarkerStore.ReadAsync(connection, null, cancellationToken);
    }

    private static async Task<string[]> ReadPreviousIdentityAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT previous_server_identity, previous_database_name FROM grimoire_platform.database_marker",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return [reader.GetString(0), reader.GetString(1)];
    }

    private static async Task<SchemaComparison> CompareShapeAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return await IdentityShape.CompareAsync(
            new ReadOnlyStatementExecutor(connection, transaction),
            cancellationToken);
    }
}
