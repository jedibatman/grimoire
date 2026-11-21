using Grimoire.Server.Configuration;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The target-database guard, the adopted identity shape step, the marker, and the
/// opt-ins, run through the production <c>migrate</c>, <c>promote-admin</c>, and web
/// readiness registrations against a real PostgreSQL 16 server.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class TargetDatabaseGuardPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Bystander = "target_bystander";
    private const string BystanderPassword = "target-bystander-test-password";

    [Fact]
    public async Task CleanCreateBuildsTheManifestShapeStampsCreatedAndRerunVerifiesWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var logs = new TestLogCollectorProvider();

        await fixture.MigrateAsync(cancellationToken, logs: logs);

        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var marker = await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Created, marker.Origin);
        Assert.Equal(identity, marker.Identity);
        Assert.Equal(LegacyIdentityShape.ManifestVersion, marker.ManifestVersion);
        Assert.Equal("v1", marker.ManifestVersion);

        var comparison = await CompareShapeAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.True(comparison.Matches, comparison.MismatchedObjectClass);
        Assert.Equal(LegacyIdentityShape.ExpectedFingerprint, comparison.ObservedFingerprint);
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
    }

    /// <summary>
    /// After a clean create, drift in an adopted table refuses the next <c>migrate</c>
    /// with the mismatched object class and leaves the database unchanged.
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
        "ALTER TABLE public.external_identities ADD CONSTRAINT external_identities_id_fkey " +
        "FOREIGN KEY (id) REFERENCES public.users (id);",
        "constraint")]
    [InlineData(
        "ALTER TABLE public.external_identities DROP CONSTRAINT external_identities_user_id_fkey; " +
        "ALTER TABLE public.external_identities ADD CONSTRAINT external_identities_user_id_fkey " +
        "FOREIGN KEY (user_id) REFERENCES public.users (id) ON DELETE RESTRICT;",
        "constraint")]
    [InlineData("ALTER TABLE public.users ALTER COLUMN product_tier SET DEFAULT 'premium';", "column")]
    [InlineData("ALTER TABLE public.users ALTER COLUMN preferred_locale SET NOT NULL;", "column")]
    [InlineData("ALTER TABLE public.external_identities ALTER COLUMN claims DROP NOT NULL;", "column")]
    [InlineData("CREATE RULE users_keep AS ON DELETE TO public.users DO INSTEAD NOTHING;", "rule")]
    public async Task DriftedOrPartialAdoptedShapeIsRefusedWithoutChanges(string driftSql, string objectClass)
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
            UPDATE grimoire_platform.target_database_marker SET manifest_version = 'v0';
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
    /// The adoption opt-in on a Phoenix shape that does not match the manifest is
    /// refused before platform migrations create the platform schema.
    /// </summary>
    [Fact]
    public async Task AdoptionOfAMismatchedShapeIsRefusedBeforeAnyChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync("ALTER TABLE public.users ADD COLUMN nickname text;", cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Adopt(identity)));

        Assert.Equal(TargetDatabaseRefusalReasons.IdentityShapeMismatch, refusal.Reason);
        Assert.Equal("column", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// A re-stamp of a restored copy whose shape drifted is refused before the run
    /// would create the missing Data Protection key.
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
        "GRANT TRIGGER ON TABLE grimoire_platform.target_database_marker TO {group}; GRANT {group} TO {web};",
        "it can write the target-database marker")]
    public async Task ColumnOrTriggerGrantThroughPublicOrAMemberRoleTripsTheFactCheck(
        string grantSql,
        string violation)
    {
        const string group = "target_column_writers";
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
    /// A Phoenix-shaped database without the adoption opt-in is refused by every mode
    /// that opens the platform connection, and none of them writes anything.
    /// </summary>
    [Fact]
    public async Task PhoenixShapedDatabaseWithoutOptInIsRefusedByEveryModeWithoutChanges()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var migrate = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.PhoenixMarkers, migrate.Reason);

        var promote = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            TargetServices.CreateGuardedAsync(fixture.TargetSettings(), cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.PhoenixMarkers, promote.Reason);

        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.PhoenixMarkers, web.Reason);

        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task AdoptionOptInVerifiesThePhoenixTablesKeepsTheirRowsAndStampsAdopted()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var users = await CountAsync("public.users", cancellationToken);
        var externalIdentities = await CountAsync("public.external_identities", cancellationToken);
        Assert.True(users > 0);

        await fixture.MigrateAsync(cancellationToken, Adopt(identity));

        var marker = await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Adopted, marker.Origin);
        Assert.Equal(identity, marker.Identity);
        Assert.Equal(users, await CountAsync("public.users", cancellationToken));
        Assert.Equal(externalIdentities, await CountAsync("public.external_identities", cancellationToken));

        // The adopted marker now admits the Phoenix tables: a plain rerun verifies, the
        // web gate opens, and a repeated opt-in is refused because a marker exists.
        await fixture.MigrateAsync(cancellationToken);
        var web = await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken);
        Assert.Equal(TargetReadinessState.Open, web.State);

        var repeated = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Adopt(identity)));
        Assert.Equal(TargetDatabaseRefusalReasons.OptInMarkerPresent, repeated.Reason);
    }

    /// <summary>
    /// The web role must hold nothing on a Phoenix table <c>migrate</c> does not adopt,
    /// even through <c>PUBLIC</c>.
    /// </summary>
    [Fact]
    public async Task PublicGrantOnAnUnadoptedPhoenixTableTripsTheFactCheck()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        await fixture.MigrateAsync(
            cancellationToken,
            Adopt(await fixture.ReadTargetIdentityAsync(cancellationToken)));
        await fixture.ExecuteTargetAdminAsync("GRANT SELECT ON TABLE public.users_tokens TO PUBLIC;", cancellationToken);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Contains("it holds a privilege on an unadopted public table", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task OptInNamingAnotherIdentityOrDatabaseIsRefusedWithoutChanges(
        bool otherServer,
        bool otherDatabase)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        var named = new TargetDatabaseIdentity(
            otherServer ? "1" + identity.SystemIdentifier : identity.SystemIdentifier,
            otherDatabase ? PostgreSqlFixture.RestoredTargetDatabase : identity.Database);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var adopt = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Adopt(named)));
        var restamp = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, new TargetMigrationArguments(false, null, named)));

        Assert.Equal(TargetDatabaseRefusalReasons.OptInMismatch, adopt.Reason);
        Assert.Equal(TargetDatabaseRefusalReasons.RestampMarkerMissing, restamp.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task OptInIsRefusedWhileAnotherSessionIsConnected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);

        // An unrelated role, not a member of either target role, whose backend the
        // migration role cannot inspect.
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
                    fixture.MigrateAsync(cancellationToken, Adopt(identity)));

                Assert.Equal(TargetDatabaseRefusalReasons.DatabaseBusy, refusal.Reason);
                Assert.Equal("session", refusal.ObjectClass);
            }

            Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

            // With the session gone, the same opt-in succeeds.
            await fixture.MigrateAsync(cancellationToken, Adopt(identity));
        }
        finally
        {
            await fixture.ExecuteTargetAdminAsync(
                $"REVOKE ALL ON DATABASE {PostgreSqlFixture.TargetDatabase} FROM {Bystander}; DROP ROLE IF EXISTS {Bystander};",
                cancellationToken);
        }
    }

    /// <summary>
    /// The opt-in session check counts client sessions only. A non-client backend on the
    /// database whose type the migration role can see, here a logical-replication
    /// walsender, does not block adoption.
    /// </summary>
    [Fact]
    public async Task OptInIgnoresANonClientBackendOnTheDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);

        await using (await fixture.ConnectTargetWalSenderAsync(cancellationToken))
        {
            await fixture.MigrateAsync(cancellationToken, Adopt(identity));
        }

        var marker = await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Adopted, marker.Origin);
    }

    /// <summary>
    /// The identity inspection connection reaches the platform database under another
    /// host alias: the name comparison would miss it, but the server identity matches.
    /// </summary>
    [Fact]
    public async Task PlatformDatabaseReachedAsLegacyUnderAnotherHostAliasIsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var legacy = new NpgsqlConnectionStringBuilder(fixture.TargetWebConnectionString);
        legacy.Host = string.Equals(legacy.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "127.0.0.1"
            : "localhost";
        Assert.False(TargetDatabaseGuard.SameConnectionName(
            fixture.TargetMigratorConnectionString,
            legacy.ConnectionString));

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            MigrateWithInspectionConnectionAsync(legacy.ConnectionString, cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.LegacyDatabase, refusal.Reason);
        Assert.Equal("connection", refusal.ObjectClass);
        Assert.Null(await ReadMarkerAsync(fixture.TargetAdminConnectionString, cancellationToken));
    }

    /// <summary>
    /// Every mode that opens the platform connection refuses a marked, otherwise valid
    /// platform database that the identity inspection connection reaches under another
    /// host alias, and none of them writes anything.
    /// </summary>
    [Theory]
    [InlineData(TargetRuntimeMode.Web, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.Migrate, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.PromoteAdmin, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.Worker, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.CatalogBootstrap, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.CatalogSync, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    [InlineData(TargetRuntimeMode.Jobs, PersistenceConfiguration.LegacyIdentityInspectionConnectionName)]
    public async Task EveryPlatformModeRefusesALegacyConnectionThatReachesThePlatformDatabase(
        TargetRuntimeMode mode,
        string legacyConnectionName)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        var alias = WithAnotherHostAlias(fixture.TargetWebConnectionString);
        Assert.False(TargetDatabaseGuard.SameConnectionName(fixture.TargetMigratorConnectionString, alias));
        Assert.False(TargetDatabaseGuard.SameConnectionName(fixture.TargetWebConnectionString, alias));
        var settings = fixture.TargetSettings();
        settings[$"ConnectionStrings:{legacyConnectionName}"] = alias;

        // Without the alias the same database opens the web gate, so it is a valid platform
        // database and the alias alone causes each refusal below.
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken)).State);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        TargetDatabaseRefusedException refusal;
        switch (mode)
        {
            // The worker follows the web policy: its readiness monitor refuses at startup.
            case TargetRuntimeMode.Web or TargetRuntimeMode.Worker:
                refusal = await AssertStartupRefusedAsync(mode, settings, TargetDatabaseRefusalReasons.LegacyDatabase, cancellationToken);
                break;
            case TargetRuntimeMode.Migrate:
                refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
                    TargetServices.MigrateAsync(settings, cancellationToken));
                break;
            default:
                await using (var services = TargetServices.Create(mode, settings))
                {
                    refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
                        services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken));
                    Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
                }

                break;
        }

        Assert.Equal(TargetDatabaseRefusalReasons.LegacyDatabase, refusal.Reason);
        Assert.Equal("connection", refusal.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// When the inspection connection's identity is unreadable the guard compares names,
    /// logs warning 1204 once, and still refuses an inspection connection that names the
    /// platform database.
    /// </summary>
    [Fact]
    public async Task UnreadableLegacyIdentityFallsBackToNamesAndWarns()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);

        // The same host, port, and database, with a password the server rejects.
        var sameName = new NpgsqlConnectionStringBuilder(fixture.TargetMigratorConnectionString)
        {
            Password = "not-the-password"
        };
        var refusedLogs = new TestLogCollectorProvider();
        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            MigrateWithInspectionConnectionAsync(sameName.ConnectionString, cancellationToken, refusedLogs));
        Assert.Equal(TargetDatabaseRefusalReasons.LegacyDatabase, refusal.Reason);
        Assert.Single(refusedLogs.Entries, static entry => entry.EventId.Id == 1204);

        // An unreachable inspection database with another name is accepted after the warning.
        var unreachable = "Host=127.0.0.1;Port=1;Database=unreachable;Username=nobody;Password=not-used;Timeout=1";
        var logs = new TestLogCollectorProvider();
        await MigrateWithInspectionConnectionAsync(unreachable, cancellationToken, logs);
        var warning = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1204);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.DoesNotContain("not-used", warning.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain("unreachable", warning.SearchableText, StringComparison.Ordinal);
    }

    /// <summary>
    /// A copy under a new name (a restore) is refused until an explicit re-stamp, which
    /// keeps the origin, records the previous identity, and reruns the grants.
    /// </summary>
    [Fact]
    public async Task RestoredCopyIsRefusedUntilRestampedAndTheRestampKeepsTheOrigin()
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
        Assert.Equal(TargetDatabaseRefusalReasons.OptInMismatch, wrongName.Reason);
        Assert.Equal(before, await fixture.DumpRestoredTargetAsync(cancellationToken));

        var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored), logs);

        var marker = await ReadMarkerAsync(migratorConnection, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Created, marker.Origin);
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
    /// The re-stamp follows the opt-in session rule: while another session is connected
    /// to the restored copy it is refused and changes nothing, and it succeeds once that
    /// session is gone.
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
    /// A restored copy of an adopted database is refused until re-stamped, and the
    /// re-stamp keeps origin <c>adopted</c> beside the Phoenix tables and records the
    /// previous identity.
    /// </summary>
    [Fact]
    public async Task RestampOfAnAdoptedRestoredCopyKeepsTheAdoptedOrigin()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var original = await fixture.ReadTargetIdentityAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken, Adopt(original));
        var users = await CountAsync("public.users", cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var migratorConnection = settings["ConnectionStrings:PlatformMigrations"]!;
        var restored = new TargetDatabaseIdentity(original.SystemIdentifier, PostgreSqlFixture.RestoredTargetDatabase);

        var web = await CheckWebReadinessAsync(settings, cancellationToken);
        Assert.Equal(TargetReadinessState.Refused, web.State);
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, web.Reason);

        var logs = new TestLogCollectorProvider();
        await TargetServices.MigrateAsync(settings, cancellationToken, Restamp(restored), logs);

        var marker = await ReadMarkerAsync(migratorConnection, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Adopted, marker.Origin);
        Assert.Equal(restored, marker.Identity);
        Assert.Equal(
            [original.SystemIdentifier, original.Database],
            await ReadPreviousIdentityAsync(migratorConnection, cancellationToken));
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1208 && entry.SearchableText.Contains("outcome=restamped", StringComparison.Ordinal));

        await using (var connection = new NpgsqlConnection(migratorConnection))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand("SELECT count(*) FROM public.users", connection);
            Assert.Equal(users, (long)(await command.ExecuteScalarAsync(cancellationToken))!);
        }

        // The re-stamped adopted copy verifies and opens.
        await TargetServices.MigrateAsync(settings, cancellationToken);
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(settings, cancellationToken)).State);
    }

    /// <summary>
    /// A dump restored onto another server keeps its database name but carries the
    /// other server's identity in its marker. Web and a plain <c>migrate</c> refuse it,
    /// a re-stamp naming the dumped identity is refused, and a re-stamp naming this
    /// server's identity records it and keeps the origin.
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
            $"UPDATE grimoire_platform.target_database_marker SET server_identity = '{dumped.SystemIdentifier}';",
            cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var plain = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, plain.Reason);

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
        Assert.Equal(TargetDatabaseRefusalReasons.OptInMismatch, wrongServer.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        await fixture.MigrateAsync(cancellationToken, Restamp(current));

        var marker = await ReadMarkerAsync(fixture.TargetMigratorConnectionString, cancellationToken);
        Assert.NotNull(marker);
        Assert.Equal(TargetMarkerOrigin.Created, marker.Origin);
        Assert.Equal(current, marker.Identity);
        Assert.Equal(
            [dumped.SystemIdentifier, dumped.Database],
            await ReadPreviousIdentityAsync(fixture.TargetMigratorConnectionString, cancellationToken));
        Assert.Equal(TargetReadinessState.Open, (await CheckWebReadinessAsync(fixture.TargetSettings(), cancellationToken)).State);
    }

    /// <summary>
    /// The worker follows the web policy (design Decision 12): it waits as pending on an
    /// unmarked database, opens once <c>migrate</c> stamps a marker for this server and
    /// database, and is refused by a marker naming another server. It never writes.
    /// </summary>
    [Fact]
    public async Task WorkerFollowsTheWebPolicyAgainstTheTargetMarker()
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
            $"UPDATE grimoire_platform.target_database_marker SET server_identity = '1{current.SystemIdentifier}';",
            cancellationToken);
        var mismatched = await fixture.DumpTargetAsync(cancellationToken);

        var refused = await CheckReadinessAsync(TargetRuntimeMode.Worker, cancellationToken);

        Assert.Equal(TargetReadinessState.Refused, refused.State);
        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, refused.Reason);
        Assert.Equal(mismatched, await fixture.DumpTargetAsync(cancellationToken));
    }

    [Fact]
    public async Task RestampWithoutAMarkerOrForACreatedMarkerBesidePhoenixTablesIsRefused()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);

        var missing = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(identity)));
        Assert.Equal(TargetDatabaseRefusalReasons.RestampMarkerMissing, missing.Reason);

        await fixture.MigrateAsync(cancellationToken);
        await fixture.ExecuteTargetAdminAsync("CREATE TABLE public.users_tokens (id uuid PRIMARY KEY);", cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        var restamp = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken, Restamp(identity)));
        var plain = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            fixture.MigrateAsync(cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.PhoenixMarkers, restamp.Reason);
        Assert.Equal(TargetDatabaseRefusalReasons.PhoenixMarkers, plain.Reason);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// "Run a writing one-shot mode against an unmarked database": each marked-writer mode
    /// refuses before writing.
    /// </summary>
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
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// The preflight prints exactly <c>&lt;server-identity&gt;:&lt;database&gt;</c> and
    /// writes nothing, on a Phoenix-shaped database and on a restored copy.
    /// </summary>
    [Fact]
    public async Task PreflightPrintsOnlyTheIdentityAndWritesNothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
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

        await fixture.MigrateAsync(cancellationToken, Adopt(identity));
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

    private static TargetMigrationArguments Adopt(TargetDatabaseIdentity identity)
    {
        return new TargetMigrationArguments(false, identity, null);
    }

    private static TargetMigrationArguments Restamp(TargetDatabaseIdentity identity)
    {
        return new TargetMigrationArguments(false, null, identity);
    }

    /// <summary>The same server and database under the other loopback name.</summary>
    private static string WithAnotherHostAlias(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        builder.Host = string.Equals(builder.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            ? "127.0.0.1"
            : "localhost";
        return builder.ConnectionString;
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
    private static Task<TargetDatabaseRefusedException> AssertWebStartupRefusedAsync(
        IReadOnlyDictionary<string, string?> settings,
        string reason,
        CancellationToken cancellationToken) =>
        AssertStartupRefusedAsync(TargetRuntimeMode.Web, settings, reason, cancellationToken);

    /// <summary>The same startup refusal for <paramref name="mode"/>, a mode with the web policy.</summary>
    private static async Task<TargetDatabaseRefusedException> AssertStartupRefusedAsync(
        TargetRuntimeMode mode,
        IReadOnlyDictionary<string, string?> settings,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var services = TargetServices.Create(mode, settings);
        var monitor = services.GetRequiredService<TargetReadinessMonitor>();

        var refusal = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            monitor.StartAsync(cancellationToken));

        Assert.Equal(reason, refusal.Reason);
        Assert.Equal(TargetReadinessState.Refused, monitor.Current.State);
        Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        return refusal;
    }

    private async Task<long> CountAsync(string table, CancellationToken cancellationToken)
    {
        return await fixture.ScalarTargetAdminAsync<long>($"SELECT count(*) FROM {table}", cancellationToken);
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
            "SELECT previous_server_identity, previous_database_name FROM grimoire_platform.target_database_marker",
            connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return [reader.GetString(0), reader.GetString(1)];
    }

    private static async Task<LegacyIdentityShapeComparison> CompareShapeAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        return await LegacyIdentityShape.CompareAsync(
            new ReadOnlyStatementExecutor(connection, transaction),
            cancellationToken);
    }

    /// <summary>
    /// Runs <c>migrate</c> with the legacy identity inspection connection set, the one
    /// other connection the guard compares with the platform database.
    /// </summary>
    private Task MigrateWithInspectionConnectionAsync(
        string inspectionConnectionString,
        CancellationToken cancellationToken,
        TestLogCollectorProvider? logs = null)
    {
        var settings = fixture.TargetSettings();
        settings[$"ConnectionStrings:{PersistenceConfiguration.LegacyIdentityInspectionConnectionName}"] =
            inspectionConnectionString;
        return TargetServices.MigrateAsync(settings, cancellationToken, logs: logs);
    }
}
