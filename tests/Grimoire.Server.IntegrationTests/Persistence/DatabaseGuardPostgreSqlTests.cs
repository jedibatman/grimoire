using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.Infrastructure.Persistence.Schema;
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

        var identity = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var marker = await ReadMarkerAsync(fixture.AdminConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(identity, marker.Identity);
        Assert.Equal(IdentityShape.ManifestVersion, marker.ManifestVersion);
        Assert.Equal("v1", marker.ManifestVersion);
        Assert.Equal(
            0L,
            await fixture.ScalarAdminAsync<long>(
                """
                SELECT count(*) FROM information_schema.columns
                WHERE table_schema = 'grimoire_platform'
                  AND table_name IN ('database_marker', 'shape_versions')
                  AND column_name = 'origin'
                """,
                cancellationToken));

        var comparison = await CompareShapeAsync(fixture.AdminConnectionString, cancellationToken);
        Assert.True(comparison.Matches, comparison.MismatchedObjectClass);
        Assert.Equal(IdentityShape.ExpectedFingerprint, comparison.ObservedFingerprint);
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1208 && entry.SearchableText.Contains("outcome=created", StringComparison.Ordinal));

        // A matching rerun verifies: no DDL, no new marker, no change at all.
        var before = await fixture.DumpDatabaseAsync(cancellationToken);
        var rerunLogs = new TestLogCollectorProvider();
        await fixture.MigrateAsync(cancellationToken, logs: rerunLogs);

        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
        Assert.DoesNotContain(rerunLogs.Entries, static entry => entry.EventId.Id == 1208);
        var credentials = Assert.Single(rerunLogs.Entries, static entry => entry.EventId.Id == 1209);
        Assert.Equal(0, credentials.Properties["provisioned"]);
        Assert.Equal(ReadinessState.Open, (await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken)).State);
    }

    /// <summary>
    /// An unmarked database whose <c>public</c> schema holds any relation, including one
    /// shaped like an earlier product schema (<c>users</c>, <c>users_tokens</c>, <c>cards</c>), is refused by every
    /// mode that opens it, and none of them writes anything.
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
        await fixture.ExecuteMigratorAsync(relationSql, cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var migrate = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(DatabaseRefusalReasons.UnmarkedPublicSchema, migrate.Reason);
        Assert.Equal("unmarked_public_schema", migrate.Reason);
        Assert.Equal("public_schema", migrate.ObjectClass);

        var promote = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            ServerServices.CreateGuardedAsync(fixture.ServerSettings(), cancellationToken));
        Assert.Equal(DatabaseRefusalReasons.UnmarkedPublicSchema, promote.Reason);

        var web = await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken);
        Assert.Equal(ReadinessState.Refused, web.State);
        Assert.Equal(DatabaseRefusalReasons.UnmarkedPublicSchema, web.Reason);

        var restamp = await Assert.ThrowsAsync<DatabaseRefusedException>(async () =>
            await fixture.MigrateAsync(
                cancellationToken,
                Restamp(await fixture.ReadDatabaseIdentityAsync(cancellationToken))));
        Assert.Equal(DatabaseRefusalReasons.RestampMarkerMissing, restamp.Reason);

        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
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
        var settings = fixture.ServerSettings();
        var admin = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString);
        if (assumesTheMigrationRole)
        {
            admin.Options = $"-c role={PostgreSqlFixture.MigratorRole}";
        }

        settings["ConnectionStrings:PlatformMigrations"] = admin.ConnectionString;
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            ServerServices.MigrateAsync(settings, cancellationToken));

        Assert.Equal(DatabaseRefusalReasons.MigrationRoleSuperuser, refusal.Reason);
        Assert.Equal("migration_role_superuser", refusal.Reason);
        Assert.Equal("role", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
        Assert.Equal(0L, await fixture.ScalarAdminAsync<long>(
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
        await fixture.ExecuteMigratorAsync("CREATE TYPE public.users AS ENUM ('placeholder');", cancellationToken);

        await Assert.ThrowsAnyAsync<PostgresException>(() => fixture.MigrateAsync(cancellationToken));

        Assert.Equal(0L, await fixture.ScalarAdminAsync<long>(PublicRelationsSql, cancellationToken));
        Assert.Null(await ReadMarkerAsync(fixture.AdminConnectionString, cancellationToken));
        var web = await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken);
        // The platform migrations committed on their own, but the web role holds no grant yet.
        Assert.Equal(ReadinessState.Pending, web.State);
        Assert.Equal(ReadinessMonitor.ObjectsPendingReason, web.Reason);

        await fixture.ExecuteMigratorAsync("DROP TYPE public.users;", cancellationToken);
        await fixture.MigrateAsync(cancellationToken);

        Assert.NotNull(await ReadMarkerAsync(fixture.AdminConnectionString, cancellationToken));
        Assert.Equal(ReadinessState.Open, (await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken)).State);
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
        await fixture.ExecuteMigratorAsync("CREATE SEQUENCE public.late_arrival;", cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        await using var connection = new NpgsqlConnection(
            new NpgsqlConnectionStringBuilder(fixture.MigratorConnectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        var identity = await DatabaseIdentity.TryReadAsync(connection, null, cancellationToken);
        var run = new MigrationRun(connection, identity!, null, MigrationIntent.Create);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            new IdentityShapeStep().RunAsync(run, cancellationToken));

        Assert.Equal(
            (DatabaseRefusalReasons.UnmarkedPublicSchema, "public_schema"),
            (refusal.Reason, refusal.ObjectClass));
        Assert.False(run.MarkerStamped);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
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
        await fixture.ExecuteAdminAsync(driftSql, cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Equal(DatabaseRefusalReasons.IdentityShapeMismatch, refusal.Reason);
        Assert.Equal(objectClass, refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));

        // Web refuses the same database at startup; it does not wait as pending.
        await AssertWebStartupRefusedAsync(
            fixture.ServerSettings(),
            DatabaseRefusalReasons.IdentityShapeMismatch,
            cancellationToken);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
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
        await fixture.ExecuteAdminAsync(
            """
            UPDATE grimoire_platform.database_marker SET manifest_version = 'v0';
            DELETE FROM grimoire_platform.data_protection_keys;
            """,
            cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Equal(DatabaseRefusalReasons.MarkerVersionUnsupported, refusal.Reason);
        Assert.Equal("marker", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));

        var web = await AssertWebStartupRefusedAsync(
            fixture.ServerSettings(),
            DatabaseRefusalReasons.MarkerVersionUnsupported,
            cancellationToken);
        Assert.Equal("marker", web.ObjectClass);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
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
        await fixture.ExecuteAdminAsync(
            $"DROP ROLE IF EXISTS {group}; CREATE ROLE {group} NOLOGIN;",
            cancellationToken);
        try
        {
            await fixture.ExecuteAdminAsync(
                grantSql.Replace("{group}", group, StringComparison.Ordinal)
                    .Replace("{web}", PostgreSqlFixture.WebRole, StringComparison.Ordinal),
                cancellationToken);

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fixture.MigrateAsync(cancellationToken));

            Assert.Contains(violation, exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            await fixture.ExecuteAdminAsync(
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
        await fixture.ExecuteAdminAsync(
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
        var original = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        await fixture.ExecuteAdminAsync(
            """
            ALTER TABLE public.users ADD COLUMN nickname text;
            DELETE FROM grimoire_platform.data_protection_keys;
            """,
            cancellationToken);
        var settings = await fixture.RestoreDatabaseCopyAsync(cancellationToken);
        var restored = new DatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredDatabaseName);
        var before = await fixture.DumpRestoredDatabaseAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            ServerServices.MigrateAsync(settings, cancellationToken, Restamp(restored)));

        Assert.Equal(DatabaseRefusalReasons.IdentityShapeMismatch, refusal.Reason);
        Assert.Equal("column", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpRestoredDatabaseAsync(cancellationToken));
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
        var original = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var settings = await fixture.RestoreDatabaseCopyAsync(cancellationToken);
        var migratorConnection = settings["ConnectionStrings:PlatformMigrations"]!;
        var restored = new DatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredDatabaseName);
        var before = await fixture.DumpRestoredDatabaseAsync(cancellationToken);

        var mismatch = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            ServerServices.MigrateAsync(settings, cancellationToken));
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, mismatch.Reason);

        var web = await CheckWebReadinessAsync(settings, cancellationToken);
        Assert.Equal(ReadinessState.Refused, web.State);
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, web.Reason);

        var wrongName = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            ServerServices.MigrateAsync(settings, cancellationToken, Restamp(original)));
        Assert.Equal(DatabaseRefusalReasons.RestampIdentityMismatch, wrongName.Reason);
        Assert.Equal(before, await fixture.DumpRestoredDatabaseAsync(cancellationToken));

        var logs = new TestLogCollectorProvider();
        await ServerServices.MigrateAsync(settings, cancellationToken, Restamp(restored), logs);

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
        await ServerServices.MigrateAsync(settings, cancellationToken);
        Assert.Equal(ReadinessState.Open, (await CheckWebReadinessAsync(settings, cancellationToken)).State);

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
        var original = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var settings = await fixture.RestoreDatabaseCopyAsync(cancellationToken);
        var restored = new DatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredDatabaseName);
        var before = await fixture.DumpRestoredDatabaseAsync(cancellationToken);

        // A web process still connected to the copy, as the web role, unpooled so that
        // closing it ends the session.
        var webConnection = new NpgsqlConnectionStringBuilder(settings["ConnectionStrings:Platform"]) { Pooling = false };
        await using (var web = new NpgsqlConnection(webConnection.ConnectionString))
        {
            await web.OpenAsync(cancellationToken);

            var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
                ServerServices.MigrateAsync(settings, cancellationToken, Restamp(restored)));

            Assert.Equal(DatabaseRefusalReasons.DatabaseBusy, refusal.Reason);
            Assert.Equal("session", refusal.ObjectClass);
        }

        Assert.Equal(before, await fixture.DumpRestoredDatabaseAsync(cancellationToken));

        await ServerServices.MigrateAsync(settings, cancellationToken, Restamp(restored));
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
        var identity = await fixture.ReadDatabaseIdentityAsync(cancellationToken);

        // An unrelated role whose backend the migration role cannot inspect.
        await fixture.ExecuteAdminAsync(
            $"""
            DROP ROLE IF EXISTS {Bystander};
            CREATE ROLE {Bystander} LOGIN PASSWORD '{BystanderPassword}' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
            GRANT CONNECT ON DATABASE {PostgreSqlFixture.DatabaseName} TO {Bystander};
            """,
            cancellationToken);
        try
        {
            var before = await fixture.DumpDatabaseAsync(cancellationToken);
            await using (var bystander = new NpgsqlConnection(
                fixture.BuildConnectionString(Bystander, BystanderPassword)))
            {
                await bystander.OpenAsync(cancellationToken);

                var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
                    fixture.MigrateAsync(cancellationToken, Restamp(identity)));

                Assert.Equal(DatabaseRefusalReasons.DatabaseBusy, refusal.Reason);
            }

            Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
        }
        finally
        {
            await fixture.ExecuteAdminAsync(
                $"REVOKE ALL ON DATABASE {PostgreSqlFixture.DatabaseName} FROM {Bystander}; DROP ROLE IF EXISTS {Bystander};",
                cancellationToken);
        }

        await using (await fixture.ConnectWalSenderAsync(cancellationToken))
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
        var current = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var dumped = new DatabaseIdentity("1" + current.SystemIdentifier, current.Database);
        await fixture.ExecuteAdminAsync(
            $"UPDATE grimoire_platform.database_marker SET server_identity = '{dumped.SystemIdentifier}';",
            cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var plain = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, plain.Reason);
        Assert.Equal("marker_mismatch", plain.Reason);

        var web = await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken);
        Assert.Equal(ReadinessState.Refused, web.State);
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, web.Reason);

        var promote = await Assert.ThrowsAsync<DatabaseRefusedException>(async () =>
        {
            await using var services = ServerServices.Create(RuntimeMode.PromoteAdmin, fixture.ServerSettings());
            await services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken);
        });
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, promote.Reason);

        var wrongServer = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(dumped)));
        Assert.Equal(DatabaseRefusalReasons.RestampIdentityMismatch, wrongServer.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken, Restamp(current));

        var marker = await ReadMarkerAsync(fixture.MigratorConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(current, marker.Identity);
        Assert.Equal(
            [dumped.SystemIdentifier, dumped.Database],
            await ReadPreviousIdentityAsync(fixture.MigratorConnectionString, cancellationToken));
        Assert.Equal(ReadinessState.Open, (await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken)).State);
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
        Assert.Equal(GuardPolicy.Web, DatabaseGuardModes.PolicyFor(RuntimeMode.Worker));
        await fixture.ResetAsync(cancellationToken);
        var unmarked = await fixture.DumpDatabaseAsync(cancellationToken);

        await using (var services = ServerServices.Create(RuntimeMode.Worker, fixture.ServerSettings()))
        {
            var pending = await services.GetRequiredService<ReadinessMonitor>().CheckNowAsync(cancellationToken);
            Assert.Equal(ReadinessState.Pending, pending.State);
            Assert.Equal(DatabaseGuard.MarkerMissingPendingReason, pending.Reason);
            Assert.False(services.GetRequiredService<IReadinessGate>().IsOpen);
        }

        Assert.Equal(unmarked, await fixture.DumpDatabaseAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken);
        Assert.Equal(ReadinessState.Open, (await CheckReadinessAsync(RuntimeMode.Worker, cancellationToken)).State);

        var current = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        await fixture.ExecuteAdminAsync(
            $"UPDATE grimoire_platform.database_marker SET server_identity = '1{current.SystemIdentifier}';",
            cancellationToken);
        var mismatched = await fixture.DumpDatabaseAsync(cancellationToken);

        var refused = await CheckReadinessAsync(RuntimeMode.Worker, cancellationToken);

        Assert.Equal(ReadinessState.Refused, refused.State);
        Assert.Equal(DatabaseRefusalReasons.MarkerMismatch, refused.Reason);
        Assert.Equal(mismatched, await fixture.DumpDatabaseAsync(cancellationToken));
    }

    [Fact]
    public async Task RestampWithoutAMarkerIsRefusedWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var identity = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var missing = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(identity)));

        Assert.Equal(DatabaseRefusalReasons.RestampMarkerMissing, missing.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
    }

    /// <summary>Each marked-writer one-shot mode refuses an unmarked database before writing.</summary>
    [Theory]
    [InlineData(RuntimeMode.PromoteAdmin)]
    [InlineData(RuntimeMode.GrantAnalytics)]
    [InlineData(RuntimeMode.CatalogBootstrap)]
    [InlineData(RuntimeMode.CatalogSync)]
    [InlineData(RuntimeMode.Jobs)]
    [InlineData(RuntimeMode.RulesIngest)]
    [InlineData(RuntimeMode.BanlistIngest)]
    public async Task WritingOneShotModeIsRefusedWithoutAMarker(RuntimeMode mode)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);
        Assert.Equal(GuardPolicy.MarkedWriter, DatabaseGuardModes.PolicyFor(mode));

        await using var services = ServerServices.Create(mode, fixture.ServerSettings());
        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken));

        Assert.Equal(DatabaseRefusalReasons.MarkerMissing, refusal.Reason);
        Assert.Equal("marker_missing", refusal.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
    }

    /// <summary>The read-only <c>playtest-coverage</c> mode refuses an unmarked database like a writer.</summary>
    [Fact]
    public async Task ReadOnlyOneShotModeIsRefusedWithoutAMarker()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);
        Assert.Equal(GuardPolicy.MarkedReader, DatabaseGuardModes.PolicyFor(RuntimeMode.PlaytestCoverage));

        await using var services = ServerServices.Create(RuntimeMode.PlaytestCoverage, fixture.ServerSettings());
        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken));

        Assert.Equal(DatabaseRefusalReasons.MarkerMissing, refusal.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
    }

    /// <summary>
    /// Behind the guard on a marked database, <c>playtest-coverage</c> opens the readiness gate,
    /// and PostgreSQL refuses a write on its sessions as a read-only transaction, so an
    /// ordinary write through the mode's connection stores no row.
    /// </summary>
    [Fact]
    public async Task ReadOnlyOneShotModeSessionsRefuseWrites()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await using var services = ServerServices.Create(RuntimeMode.PlaytestCoverage, fixture.ServerSettings());
        await services.GetRequiredService<OneShotGuard>().RunAsync(cancellationToken);
        Assert.True(services.GetRequiredService<IReadinessGate>().IsOpen);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        await using var connection = new NpgsqlConnection(services.GetRequiredService<PlatformConnection>().ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            """
            INSERT INTO public.mtg_rulesets (id, rules_version, source_kind, source_uri, source_sha256, parser_version,
                status, ingested_at, inserted_at, updated_at)
            VALUES ('c4000000-0000-4000-8000-000000000001', 'v', 'file', 'rules.txt', 'sha', 'structural-v1',
                'completed', now(), now(), now())
            """,
            connection);

        var refused = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(cancellationToken));

        Assert.Equal(PostgresErrorCodes.ReadOnlySqlTransaction, refused.SqlState);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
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
        var identity = await fixture.ReadDatabaseIdentityAsync(cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        using (var output = new StringWriter())
        {
            var printed = await DatabaseIdentityPreflight.RunAsync(
                fixture.MigratorConnectionString,
                output,
                cancellationToken);

            Assert.Equal(identity, printed);
            Assert.Equal(identity.Value + output.NewLine, output.ToString());
        }

        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken);
        var settings = await fixture.RestoreDatabaseCopyAsync(cancellationToken);
        var restoredBefore = await fixture.DumpRestoredDatabaseAsync(cancellationToken);
        using (var output = new StringWriter())
        {
            await DatabaseIdentityPreflight.RunAsync(
                settings["ConnectionStrings:PlatformMigrations"]!,
                output,
                cancellationToken);

            Assert.Equal(
                $"{identity.SystemIdentifier}:{PostgreSqlFixture.RestoredDatabaseName}{output.NewLine}",
                output.ToString());
        }

        Assert.Equal(restoredBefore, await fixture.DumpRestoredDatabaseAsync(cancellationToken));
    }

    [Fact]
    public async Task UnreadableServerIdentityFailsClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);

        // Function privileges live in the database's own catalog, so the per-test reset
        // restores the default.
        await fixture.ExecuteAdminAsync(
            "REVOKE EXECUTE ON FUNCTION pg_catalog.pg_control_system() FROM PUBLIC;",
            cancellationToken);
        var before = await fixture.DumpDatabaseAsync(cancellationToken);

        var migrate = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        var preflight = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            DatabaseIdentityPreflight.RunAsync(
                fixture.MigratorConnectionString,
                TextWriter.Null,
                cancellationToken));
        var web = await CheckWebReadinessAsync(fixture.ServerSettings(), cancellationToken);

        Assert.Equal(DatabaseRefusalReasons.IdentityUnreadable, migrate.Reason);
        Assert.Equal(DatabaseRefusalReasons.IdentityUnreadable, preflight.Reason);
        Assert.Equal(ReadinessState.Refused, web.State);
        Assert.Equal(DatabaseRefusalReasons.IdentityUnreadable, web.Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(cancellationToken));
    }

    private static MigrationArguments Restamp(DatabaseIdentity identity)
    {
        return new MigrationArguments(false, identity);
    }

    /// <summary>One web readiness pass, as the web process's monitor runs it.</summary>
    private static async Task<ReadinessSnapshot> CheckWebReadinessAsync(
        IReadOnlyDictionary<string, string?> settings,
        CancellationToken cancellationToken)
    {
        await using var services = ServerServices.Create(RuntimeMode.Web, settings);
        return await services
            .GetRequiredService<ReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }

    /// <summary>One readiness pass of <paramref name="mode"/>, as its process's monitor runs it.</summary>
    private async Task<ReadinessSnapshot> CheckReadinessAsync(
        RuntimeMode mode,
        CancellationToken cancellationToken)
    {
        await using var services = ServerServices.Create(mode, fixture.ServerSettings());
        return await services
            .GetRequiredService<ReadinessMonitor>()
            .CheckNowAsync(cancellationToken);
    }

    /// <summary>
    /// Web startup as the host runs it: the monitor's first pass throws a refusal, which
    /// fails host start and exits non-zero, instead of starting not-ready.
    /// </summary>
    private static async Task<DatabaseRefusedException> AssertWebStartupRefusedAsync(
        IReadOnlyDictionary<string, string?> settings,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var services = ServerServices.Create(RuntimeMode.Web, settings);
        var monitor = services.GetRequiredService<ReadinessMonitor>();

        var refusal = await Assert.ThrowsAsync<DatabaseRefusedException>(() =>
            monitor.StartAsync(cancellationToken));

        Assert.Equal(reason, refusal.Reason);
        Assert.Equal(ReadinessState.Refused, monitor.Current.State);
        Assert.False(services.GetRequiredService<IReadinessGate>().IsOpen);
        return refusal;
    }

    private static async Task<DatabaseMarkerState?> ReadMarkerAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        return await DatabaseMarkerStore.ReadAsync(connection, null, cancellationToken);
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
