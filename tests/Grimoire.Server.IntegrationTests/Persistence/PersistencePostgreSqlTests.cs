using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class PersistencePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly string[] ExpectedLegacySecurityFacts =
    [
        "database.connect=true",
        "role.bypass_rls=false",
        "role.can_login=true",
        "role.create_db=false",
        "role.create_role=false",
        "role.memberships=0",
        "role.replication=false",
        "role.superuser=false",
        "schema.create=false",
        "schema.usage=true",
        "setting.default_transaction_read_only=on",
        "table.catalog_imports.select=true",
        "table.catalog_oracle_cards.delete=false",
        "table.catalog_oracle_cards.insert=false",
        "table.catalog_oracle_cards.references=false",
        "table.catalog_oracle_cards.select=true",
        "table.catalog_oracle_cards.trigger=false",
        "table.catalog_oracle_cards.truncate=false",
        "table.catalog_oracle_cards.update=false",
        "table.catalog_prints.select=true",
        "table.catalog_sets.select=true",
        "function.levenshtein_less_equal.execute=true",
        "function.similarity.execute=true",
        "function.word_similarity.execute=true",
        "table.fixture_sentinel.select=false"
    ];

    private static readonly string[] WriteDeniedSqlStates = ["25006", "42501"];

    // mtg/scryfall concepts in tests/Fixtures/catalog/legacy-catalog.v2.sql.
    private const int FixtureMtgConceptCount = 86;

    // Values seeded into the legacy fixture; none may reach a log event.
    private static readonly string[] SeededRowSentinels =
    [
        "Alpha Card",
        "Fire // Ice",
        "20000000-0000-0000-0000-000000000001",
        "30000000-0000-0000-0000-000000000001",
        "alpha card"
    ];

    private static readonly string[] GuardedRawWrites =
    [
        "INSERT INTO public.catalog_oracle_cards (id, game, provider, name, face_names, search_text) VALUES ('ffffffff-ffff-ffff-ffff-ffffffffffff', 'mtg', 'scryfall', 'Forbidden', ARRAY['Forbidden']::character varying(255)[], 'forbidden')",
        "UPDATE public.catalog_oracle_cards SET name = 'Forbidden'",
        "DELETE FROM public.catalog_prints",
        "TRUNCATE public.catalog_prints",
        "ALTER TABLE public.catalog_oracle_cards ADD COLUMN forbidden text",
        "CREATE TABLE public.forbidden_create (id integer)",
        "DROP TABLE public.catalog_prints",
        "SELECT 1; DELETE FROM public.catalog_prints",
        "WITH gone AS (DELETE FROM public.catalog_prints RETURNING id) SELECT count(*) FROM gone",
        "SELECT * INTO public.forbidden_copy FROM public.catalog_prints"
    ];

    private static readonly string[] ExpectedTargetOwnershipAndSecurityFacts =
    [
        "database.owner=target_migrator",
        "migrator.schema_create=true",
        "role.target_migrator=login:true,super:false,createdb:false,createrole:false,replication:false,bypassrls:false",
        "role.target_web=login:true,super:false,createdb:false,createrole:false,replication:false,bypassrls:false",
        "schema.owner=target_migrator",
        "table.__ef_migrations_history.owner=target_migrator",
        "table.data_protection_keys.owner=target_migrator",
        "table.legacy_catalog_verifications.owner=target_migrator",
        "table.target_database_marker.owner=target_migrator",
        "web.database_connect=true",
        "web.history_insert=false",
        "web.history_select=true",
        "web.schema_create=false",
        "web.schema_usage=true",
        "web.verification_delete=true",
        "web.verification_insert=true",
        "web.verification_select=true",
        "web.verification_truncate=false",
        "web.verification_update=true"
    ];

    private static readonly string[] TargetDdlDeniedSqlStates = ["42501"];

    private static readonly string[] TargetWebDeniedDdl =
    [
        "CREATE TABLE grimoire_platform.forbidden_create (id integer);",
        "ALTER TABLE grimoire_platform.migrator_ddl_probe ADD COLUMN forbidden text;",
        "DROP TABLE grimoire_platform.migrator_ddl_probe;"
    ];

    [Fact]
    public async Task MigrationCreatesOnlyTargetObjectsIsIdempotentAndLeavesLegacyUnchanged()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        var targetPrincipalsBefore = await fixture.CaptureTargetPrincipalSnapshotAsync(
            cancellationToken);

        // An unreachable legacy connection: the guard falls back to comparing names.
        const string unreachableLegacy =
            "Host=127.0.0.1;Port=1;Database=unreachable;Username=nobody;Password=not-used;Timeout=1";

        await fixture.MigrateAsync(cancellationToken, legacyCatalogConnectionString: unreachableLegacy);

        Assert.Equal(
            targetPrincipalsBefore,
            await fixture.CaptureTargetPrincipalSnapshotAsync(cancellationToken));
        var firstTargetShape = await CaptureTargetShapeAsync(cancellationToken);
        var targetTables = await ReadTargetUserTablesAsync(cancellationToken);
        Assert.NotEmpty(targetTables);
        Assert.All(targetTables, static table => Assert.True(
            table.StartsWith("grimoire_platform.", StringComparison.Ordinal) ||
            table.StartsWith("grimoire_identity.", StringComparison.Ordinal) ||
            table is "public.users" or "public.external_identities",
            table));
        Assert.Contains("grimoire_platform.legacy_catalog_verifications", targetTables);
        Assert.Contains("grimoire_platform.target_database_marker", targetTables);
        Assert.Contains("grimoire_platform.data_protection_keys", targetTables);
        Assert.Contains(targetTables, static table =>
            table.Contains("migrations", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(
            ExpectedTargetOwnershipAndSecurityFacts.Order(StringComparer.Ordinal),
            await fixture.ReadTargetOwnershipAndSecurityFactsAsync(cancellationToken));
        var targetSecurityBefore = await fixture.CaptureTargetSecuritySnapshotAsync(
            cancellationToken);
        await ExecuteTargetCommandAsync(
            fixture.TargetMigratorConnectionString,
            "CREATE TABLE grimoire_platform.migrator_ddl_probe (id integer PRIMARY KEY);",
            cancellationToken);

        foreach (var sql in TargetWebDeniedDdl)
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteTargetCommandAsync(
                    fixture.TargetWebConnectionString,
                    sql,
                    cancellationToken));
            Assert.Contains(exception.SqlState, TargetDdlDeniedSqlStates);
        }

        await ExecuteTargetCommandAsync(
            fixture.TargetMigratorConnectionString,
            "DROP TABLE grimoire_platform.migrator_ddl_probe;",
            cancellationToken);

        await fixture.MigrateAsync(cancellationToken, legacyCatalogConnectionString: unreachableLegacy);

        Assert.Equal(firstTargetShape, await CaptureTargetShapeAsync(cancellationToken));
        Assert.Equal(
            targetSecurityBefore,
            await fixture.CaptureTargetSecuritySnapshotAsync(cancellationToken));
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task MatchingInspectionRecordsExactlyOneVerificationAndIgnoresUnrelatedObjects()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        using var logs = new TestLogCollectorProvider();
        await using var services = CreateServices(
            fixture.LegacyReaderBaseConnectionString,
            logs);
        await MigrateAndOpenAsync(services, cancellationToken);
        var inspectionRunner = services.GetRequiredService<ILegacyCatalogInspectionRunner>();
        var gatedBeforeInspection = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);

        var first = await inspectionRunner.RunAsync(cancellationToken);
        var second = await inspectionRunner.RunAsync(cancellationToken);
        var gatedAfterInspection = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);

        Assert.Equal(CatalogState.Incompatible, gatedBeforeInspection.State);
        Assert.Equal("legacy_catalog_verification_required", gatedBeforeInspection.Reason);
        Assert.Equal(CatalogState.Available, first.State);
        Assert.True(first.VerificationRecorded);
        Assert.Equal(first.ExpectedFingerprint, first.ObservedFingerprint);
        Assert.Equal(first.ConnectionIdentityHash, second.ConnectionIdentityHash);
        Assert.Equal(CatalogState.Available, gatedAfterInspection.State);
        Assert.Equal(1L, await CountTargetVerificationsAsync(cancellationToken));
        var recordedLogs = logs.Entries
            .Where(TargetLogEvents.IsInspectionRecorded)
            .ToArray();
        Assert.Equal(2, recordedLogs.Length);
        Assert.All(recordedLogs, entry => AssertInspectionLogRedacted(
            entry,
            first.ConnectionIdentityHash,
            fixture.LegacyReaderBaseConnectionString));
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task CompatibleSourceIsRefusedUntilMigrationAndExplicitInspection()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        var rawProbe = services.GetRequiredService<ILegacyCatalogObservationProbe>();
        var gatedProbe = services.GetRequiredService<ICatalogStateProbe>();
        var reader = services.GetRequiredService<ICatalogReader>();

        var rawBeforeMigration = await rawProbe.ObserveAsync(cancellationToken);
        var gatedBeforeMigration = await gatedProbe.ObserveAsync(cancellationToken);
        var readerBeforeMigration = await Assert.ThrowsAsync<CatalogUnavailableException>(() =>
            reader.ListAsync(query: null, page: 1, cancellationToken));

        Assert.Equal(CatalogState.Available, rawBeforeMigration.State);
        Assert.Equal(CatalogState.Incompatible, gatedBeforeMigration.State);
        Assert.Equal("legacy_catalog_verification_required", gatedBeforeMigration.Reason);
        Assert.Equal(CatalogState.Incompatible, readerBeforeMigration.State.State);

        await MigrateAndOpenAsync(services, cancellationToken);

        var gatedBeforeInspection = await gatedProbe.ObserveAsync(cancellationToken);
        var readerBeforeInspection = await Assert.ThrowsAsync<CatalogUnavailableException>(() =>
            reader.ListAsync(query: null, page: 1, cancellationToken));

        Assert.Equal(CatalogState.Incompatible, gatedBeforeInspection.State);
        Assert.Equal("legacy_catalog_verification_required", gatedBeforeInspection.Reason);
        Assert.Equal(CatalogState.Incompatible, readerBeforeInspection.State.State);

        var inspection = await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);
        var gatedAfterInspection = await gatedProbe.ObserveAsync(cancellationToken);
        var page = await reader.ListAsync(query: null, page: 1, cancellationToken);

        Assert.Equal(CatalogState.Available, inspection.State);
        Assert.True(inspection.VerificationRecorded);
        Assert.Equal(CatalogState.Available, gatedAfterInspection.State);
        Assert.NotEmpty(page.Items);
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task VerificationForDifferentConnectionIdentityDoesNotAuthorizeReader()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await using var primaryServices = CreateServices(fixture.LegacyReaderBaseConnectionString);
        await MigrateAndOpenAsync(primaryServices, cancellationToken);
        var primaryInspection = await primaryServices
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);

        await using var alternateServices = CreateServices(
            fixture.AlternateLegacyReaderBaseConnectionString);
        var alternateRawState = await alternateServices
            .GetRequiredService<ILegacyCatalogObservationProbe>()
            .ObserveAsync(cancellationToken);
        var alternateGatedState = await alternateServices
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);
        var readerFailure = await Assert.ThrowsAsync<CatalogUnavailableException>(() =>
            alternateServices
                .GetRequiredService<ICatalogReader>()
                .ListAsync(query: null, page: 1, cancellationToken));

        Assert.Equal(CatalogState.Available, primaryInspection.State);
        Assert.NotEqual(
            primaryInspection.ConnectionIdentityHash,
            alternateRawState.ConnectionIdentityHash);
        Assert.Equal(CatalogState.Available, alternateRawState.State);
        Assert.Equal(CatalogState.Incompatible, alternateGatedState.State);
        Assert.Equal("legacy_catalog_verification_required", alternateGatedState.Reason);
        Assert.Equal("verification", alternateGatedState.ObjectClass);
        Assert.Equal(CatalogState.Incompatible, readerFailure.State.State);
        Assert.Equal(1L, await CountTargetVerificationsAsync(cancellationToken));
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task CleanMigratedTargetWithoutLegacyConnectionReportsAbsent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = CreateServices(legacyConnectionString: null);
        await MigrateAndOpenAsync(services, cancellationToken);

        var connectionProvider = services.GetRequiredService<ILegacyCatalogConnectionProvider>();
        var state = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);

        Assert.False(connectionProvider.IsConfigured);
        Assert.Null(connectionProvider.DataSource);
        Assert.Equal(CatalogState.Absent, state.State);
    }

    [Fact]
    public async Task ReadinessReportsMigrationsOutOfDateForReachableUnmigratedTarget()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Equal(PlatformReadinessResult.MigrationsOutOfDateReason, readiness.Reason);
    }

    [Fact]
    public async Task ReadinessReportsReadyAfterMigrationAndRuntimeGrants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings());
        await fixture.MigrateAsync(cancellationToken);

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.True(readiness.IsReady);
        Assert.Null(readiness.Reason);
    }

    [Fact]
    public async Task ReadinessReportsStableSanitizedReasonForUnreachableTarget()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        const string unreachable =
            "Host=127.0.0.1;Port=1;Database=private_probe_database;Username=nobody;Password=not-used;Timeout=1";
        await using var services = CreateServices(
            legacyConnectionString: null,
            platformConnectionString: unreachable);

        var readiness = await services
            .GetRequiredService<IPlatformReadinessProbe>()
            .CheckAsync(cancellationToken);

        Assert.False(readiness.IsReady);
        Assert.Contains(
            readiness.Reason,
            new[]
            {
                PlatformReadinessResult.DatabaseUnreachableReason,
                PlatformReadinessResult.ProbeFailedReason
            });
        Assert.DoesNotContain("127.0.0.1", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("private_probe_database", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("nobody", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("not-used", readiness.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain(unreachable, readiness.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrationRunnerRequiresDedicatedMigrationConnection()
    {
        await using var services = CreateServices(
            legacyConnectionString: null,
            includeMigrationConnection: false);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            services
                .GetRequiredService<IPlatformMigrationRunner>()
                .RunAsync(TargetMigrationArguments.None, TestContext.Current.CancellationToken));

        Assert.Contains(
            "ConnectionStrings:PlatformMigrations",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task MigrationRunnerTreatsABlankMigrationConnectionAsMissing()
    {
        await using var services = CreateServices(
            legacyConnectionString: null,
            migrationConnectionString: "   ");

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            services
                .GetRequiredService<IPlatformMigrationRunner>()
                .RunAsync(TargetMigrationArguments.None, TestContext.Current.CancellationToken));

        Assert.Equal(
            "ConnectionStrings:PlatformMigrations is required for migration mode.",
            exception.Message);
    }

    [Theory]
    [InlineData(LegacySchemaVariant.Absent, CatalogState.Absent, "table")]
    [InlineData(LegacySchemaVariant.Partial, CatalogState.Incompatible, "table")]
    [InlineData(LegacySchemaVariant.TypeDrift, CatalogState.Incompatible, "column")]
    [InlineData(LegacySchemaVariant.IndexDrift, CatalogState.Incompatible, "index")]
    [InlineData(
        LegacySchemaVariant.WrongPrincipalSchemaForeignKey,
        CatalogState.Incompatible,
        "foreign_key")]
    [InlineData(LegacySchemaVariant.UnusableIndex, CatalogState.Incompatible, "index")]
    [InlineData(LegacySchemaVariant.UniqueIndexDrift, CatalogState.Incompatible, "index")]
    [InlineData(LegacySchemaVariant.MissingPrivilege, CatalogState.Incompatible, "privilege")]
    public async Task InspectionClassifiesAbsentAndRequiredShapeDriftWithoutRecordingSuccess(
        LegacySchemaVariant variant,
        CatalogState expectedState,
        string expectedObjectClass)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(variant, cancellationToken);
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        await MigrateAndOpenAsync(services, cancellationToken);

        var observation = await services
            .GetRequiredService<ILegacyCatalogObservationProbe>()
            .ObserveAsync(cancellationToken);
        var inspection = await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);

        Assert.Equal(expectedState, observation.State);
        Assert.Equal(expectedObjectClass, observation.ObjectClass);
        Assert.Equal(expectedState, inspection.State);
        Assert.Equal(expectedObjectClass, inspection.ObjectClass);
        Assert.False(inspection.VerificationRecorded);
        Assert.Equal(0L, await CountTargetVerificationsAsync(cancellationToken));
    }

    [Fact]
    public async Task IncompatibleReinspectionClearsAStaleSuccessfulVerification()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        using var logs = new TestLogCollectorProvider();
        await using var services = CreateServices(
            fixture.LegacyReaderBaseConnectionString,
            logs);
        await MigrateAndOpenAsync(services, cancellationToken);
        var inspectionRunner = services.GetRequiredService<ILegacyCatalogInspectionRunner>();
        var reader = services.GetRequiredService<ICatalogReader>();

        var matching = await inspectionRunner.RunAsync(cancellationToken);
        Assert.Equal(CatalogState.Available, matching.State);
        Assert.Equal(1L, await CountTargetVerificationsAsync(cancellationToken));

        await ExecuteLegacyAdminAsync(
            """
            DROP INDEX public.catalog_oracle_cards_search_text_trgm_idx;
            CREATE INDEX catalog_oracle_cards_search_text_trgm_idx
                ON public.catalog_oracle_cards (search_text);
            """,
            cancellationToken);

        var driftedState = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);
        var readerFailure = await Assert.ThrowsAsync<CatalogUnavailableException>(() =>
            reader.ListAsync(query: null, page: 1, cancellationToken));
        var incompatible = await inspectionRunner.RunAsync(cancellationToken);

        Assert.Equal(CatalogState.Incompatible, driftedState.State);
        Assert.Equal("index", driftedState.ObjectClass);
        Assert.Equal(CatalogState.Incompatible, readerFailure.State.State);
        Assert.Equal(CatalogState.Incompatible, incompatible.State);
        Assert.False(incompatible.VerificationRecorded);
        Assert.Equal(0L, await CountTargetVerificationsAsync(cancellationToken));
        var refusalLog = Assert.Single(
            logs.Entries,
            TargetLogEvents.IsInspectionRefused);
        Assert.Equal(LogLevel.Warning, refusalLog.Level);
        Assert.Equal("index", refusalLog.Properties["objectClass"]);
        Assert.Equal(LegacyCatalogShape.ManifestVersion, refusalLog.Properties["manifestVersion"]);
        Assert.Equal("v2", refusalLog.Properties["manifestVersion"]);
        Assert.Equal("incompatible", refusalLog.Properties["catalogState"]);
        Assert.Equal("required_index_incompatible", refusalLog.Properties["reason"]);
        AssertInspectionLogRedacted(
            refusalLog,
            incompatible.ConnectionIdentityHash,
            fixture.LegacyReaderBaseConnectionString);
        foreach (var rowValue in SeededRowSentinels)
        {
            Assert.DoesNotContain(rowValue, refusalLog.SearchableText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task LatestCompletedImportControlsNotReadyAndAvailableStates()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.NotReady, cancellationToken);
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 11, 17, 0, 0, 0, TimeSpan.Zero));
        await using var services = CreateServices(
            fixture.LegacyReaderBaseConnectionString,
            timeProvider: clock);
        await MigrateAndOpenAsync(services, cancellationToken);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();
        var inspectionRunner = services.GetRequiredService<ILegacyCatalogInspectionRunner>();
        var reader = services.GetRequiredService<ICatalogReader>();

        var notReady = await stateProbe.ObserveAsync(cancellationToken);
        var unavailable = await Assert.ThrowsAsync<CatalogUnavailableException>(() =>
            reader.ListAsync(query: null, page: 1, cancellationToken));
        var notReadyInspection = await inspectionRunner.RunAsync(cancellationToken);
        var stillNotReady = await stateProbe.ObserveAsync(cancellationToken);

        Assert.Equal(CatalogState.NotReady, notReady.State);
        Assert.Equal(CatalogState.NotReady, unavailable.State.State);
        Assert.Equal(CatalogState.NotReady, notReadyInspection.State);
        Assert.True(notReadyInspection.VerificationRecorded);
        Assert.Equal(1L, await CountTargetVerificationsAsync(cancellationToken));
        Assert.Equal(CatalogState.NotReady, stillNotReady.State);
        Assert.Equal(notReady.ExpectedFingerprint, notReady.ObservedFingerprint);

        await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);
        clock.Advance(CatalogReadiness.CacheLifetime);

        var available = await stateProbe.ObserveAsync(cancellationToken);
        Assert.Equal(CatalogState.Available, available.State);
        Assert.NotEmpty((await reader.ListAsync(
            query: null,
            page: 1,
            cancellationToken)).Items);
    }

    [Fact]
    public async Task CatalogReaderPreservesIdentifiersOrderingLiteralSearchAndDefensiveFeaturedJoin()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        var reader = services.GetRequiredService<ICatalogReader>();
        await MigrateAndOpenAsync(services, cancellationToken);
        await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);

        var firstPage = await reader.ListAsync(query: null, page: 1, cancellationToken);
        var lastPage = await reader.ListAsync(query: null, page: 5, cancellationToken);

        Assert.Equal(20, firstPage.Items.Count);
        Assert.Equal(1, firstPage.Page);
        Assert.Equal(20, firstPage.PageSize);
        Assert.True(firstPage.HasMore);
        Assert.Equal(5, lastPage.Page);
        Assert.Equal(FixtureMtgConceptCount - 80, lastPage.Items.Count);
        Assert.False(lastPage.HasMore);
        Assert.Equal(
            [
                Guid.Parse("20000000-0000-0000-0000-000000000001"),
                Guid.Parse("20000000-0000-0000-0000-000000000002")
            ],
            firstPage.Items
                .Where(static item => item.Name == "Alpha Card")
                .Select(static item => item.Id)
                .ToArray());

        await AssertSingleSearchResultAsync(reader, "fire // ice", "Fire // Ice", cancellationToken);
        await AssertSingleSearchResultAsync(reader, "%", "Percent % Mage", cancellationToken);
        await AssertSingleSearchResultAsync(reader, "r_s", "Under_score Adept", cancellationToken);
        await AssertSingleSearchResultAsync(
            reader,
            "\\",
            "Back\\slash Familiar",
            cancellationToken);
        Assert.Empty((await reader.ListAsync(
            "Cross Source Sentinel",
            1,
            cancellationToken)).Items);

        var alpha = await reader.GetDetailAsync(
            Guid.Parse("20000000-0000-0000-0000-000000000001"),
            cancellationToken);
        var otherSource = await reader.GetDetailAsync(
            Guid.Parse("50000000-0000-0000-0000-000000000001"),
            cancellationToken);

        Assert.NotNull(alpha);
        Assert.Equal(
            Guid.Parse("30000000-0000-0000-0000-000000000001"),
            alpha.FeaturedPrint?.Id);
        Assert.Null(otherSource);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            reader.ListAsync(query: null, page: 0, cancellationToken));
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task CatalogReaderPropagatesRealCommandCancellation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        await MigrateAndOpenAsync(services, cancellationToken);
        await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);
        var reader = services.GetRequiredService<ICatalogReader>();
        await using (var lockConnection = await fixture.AcquireCatalogAccessExclusiveLockAsync(
                         cancellationToken))
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cancellation.CancelAfter(TimeSpan.FromMilliseconds(300));
            var stopwatch = Stopwatch.StartNew();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                reader.ListAsync(query: null, page: 1, cancellation.Token));

            Assert.True(
                stopwatch.Elapsed >= TimeSpan.FromMilliseconds(100),
                $"The command returned before the lock-blocked cancellation window: {stopwatch.Elapsed}.");
        }

        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task EveryLegacyContextSaveOverloadFailsBeforeCreatingASqlCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var legacyBefore = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        var interceptor = new CommandCreationCountingInterceptor();
        var options = new DbContextOptionsBuilder<LegacyCatalogDbContext>()
            .UseNpgsql(fixture.LegacyReaderConnectionString)
            .AddInterceptors(interceptor)
            .Options;
        await using var context = new LegacyCatalogDbContext(options);
        context.OracleCards.Add(new LegacyCatalogOracleCard
        {
            Id = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"),
            Game = "mtg",
            Provider = "scryfall",
            Name = "Forbidden",
            FaceNames = ["Forbidden"],
            SearchText = "forbidden"
        });

        Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
        Assert.Throws<InvalidOperationException>(() => context.SaveChanges(acceptAllChangesOnSuccess: false));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync(cancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await context.SaveChangesAsync(
                acceptAllChangesOnSuccess: false,
                cancellationToken));

        Assert.Equal(0, interceptor.CommandsCreated);
        Assert.Equal(
            legacyBefore,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task ProductionLegacyContextRejectsEveryWritePathBeforeTheServerWithoutDrift()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var before = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        var factory = services.GetRequiredService<IDbContextFactory<LegacyCatalogDbContext>>();
        Assert.IsType<LegacyCatalogDbContextFactory>(factory);

        await using (var context = await factory.CreateDbContextAsync(cancellationToken))
        {
            // Reads still pass the guard.
            Assert.True(await context.OracleCards.AnyAsync(cancellationToken));

            AssertRejectedByGuard(await Assert.ThrowsAnyAsync<Exception>(() =>
                context.Database.MigrateAsync(cancellationToken)));
            AssertRejectedByGuard(await Assert.ThrowsAnyAsync<Exception>(() =>
                context.OracleCards.ExecuteDeleteAsync(cancellationToken)));
            AssertRejectedByGuard(await Assert.ThrowsAnyAsync<Exception>(() =>
                context.OracleCards.ExecuteUpdateAsync(
                    setters => setters.SetProperty(card => card.Name, "Forbidden"),
                    cancellationToken)));
            AssertRejectedByGuard(await Assert.ThrowsAnyAsync<Exception>(() =>
                context.Prints
                    .Where(print => print.SetCode == "lea")
                    .ExecuteDeleteAsync(cancellationToken)));

            foreach (var sql in GuardedRawWrites)
            {
                AssertRejectedByGuard(await Assert.ThrowsAnyAsync<Exception>(() =>
                    context.Database.ExecuteSqlRawAsync(sql, cancellationToken)));
            }

            AssertRejectedByGuard(Assert.ThrowsAny<Exception>(() =>
                context.Database.ExecuteSqlRaw("DELETE FROM public.catalog_prints")));
        }

        await using (var context = await factory.CreateDbContextAsync(cancellationToken))
        {
            // The tables already exist, so EnsureCreated has nothing to create.
            Assert.False(await context.Database.EnsureCreatedAsync(cancellationToken));
        }

        await using (var context = await factory.CreateDbContextAsync(cancellationToken))
        {
            context.OracleCards.Add(new LegacyCatalogOracleCard
            {
                Id = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"),
                Game = "mtg",
                Provider = "scryfall",
                Name = "Forbidden",
                FaceNames = ["Forbidden"],
                SearchText = "forbidden"
            });

            Assert.Throws<InvalidOperationException>(() => context.SaveChanges());
            Assert.Throws<InvalidOperationException>(() =>
                context.SaveChanges(acceptAllChangesOnSuccess: false));
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await context.SaveChangesAsync(cancellationToken));
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
                await context.SaveChangesAsync(
                    acceptAllChangesOnSuccess: false,
                    cancellationToken));
        }

        Assert.Equal(
            before,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public async Task ProductionLegacyConnectionIsReadOnlyAndDatabaseRejectsDmlAndDdlWithoutDrift()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var before = await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken);
        Assert.Equal(
            ExpectedLegacySecurityFacts.Order(StringComparer.Ordinal),
            await fixture.ReadLegacySecurityFactsAsync(cancellationToken));
        await using var services = CreateServices(fixture.LegacyReaderBaseConnectionString);
        var connectionProvider = services.GetRequiredService<ILegacyCatalogConnectionProvider>();
        var dataSource = connectionProvider.GetRequiredDataSource();

        var applicationConnection = dataSource.ConnectionString;
        var applicationSettings = new NpgsqlConnectionStringBuilder(applicationConnection);
        Assert.Equal("-c default_transaction_read_only=on", applicationSettings.Options);

        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            await using var command = new NpgsqlCommand("SHOW transaction_read_only;", connection);
            Assert.Equal("on", await command.ExecuteScalarAsync(cancellationToken));
        }

        var deniedCommands = new[]
        {
            """
            INSERT INTO public.catalog_oracle_cards
                (id, game, provider, name, face_names, search_text, featured_print_id)
            VALUES
                ('ffffffff-ffff-ffff-ffff-ffffffffffff', 'mtg', 'scryfall', 'Forbidden',
                 ARRAY['Forbidden']::character varying(255)[], 'forbidden', NULL);
            """,
            "UPDATE public.catalog_oracle_cards SET name = 'Forbidden' WHERE name = 'Alpha Card';",
            "DELETE FROM public.catalog_oracle_cards WHERE name = 'Alpha Card';",
            "ALTER TABLE public.catalog_oracle_cards ADD COLUMN forbidden text;"
        };

        foreach (var sql in deniedCommands)
        {
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteApplicationCommandAsync(connectionProvider, sql, cancellationToken));
            Assert.Contains(exception.SqlState, WriteDeniedSqlStates);
        }

        Assert.Equal(
            before,
            await fixture.CaptureLegacyInvariantSnapshotAsync(cancellationToken));
    }

    [Fact]
    public void LegacyConnectionProviderRejectsCallerSuppliedPostgreSqlOptions()
    {
        var connection = new NpgsqlConnectionStringBuilder(
            fixture.LegacyReaderBaseConnectionString)
        {
            Options = "-c default_transaction_read_only=off"
        };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            LegacyCatalogConnectionProvider.Create(connection.ConnectionString));

        Assert.Contains("must not supply PostgreSQL Options", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A catalog <c>inspect-legacy</c> provider: the platform context binds to the web
    /// role, and its write gate opens only after <see cref="MigrateAndOpenAsync"/>.
    /// </summary>
    private ServiceProvider CreateServices(
        string? legacyConnectionString,
        TestLogCollectorProvider? logProvider = null,
        string? platformConnectionString = null,
        string? migrationConnectionString = null,
        bool includeMigrationConnection = true,
        TimeProvider? timeProvider = null)
    {
        var values = fixture.TargetSettings(legacyConnectionString);
        values["ConnectionStrings:Platform"] =
            platformConnectionString ?? fixture.TargetWebConnectionString;
        if (includeMigrationConnection)
        {
            values["ConnectionStrings:PlatformMigrations"] =
                migrationConnectionString ?? fixture.TargetMigratorConnectionString;
        }
        else
        {
            values.Remove("ConnectionStrings:PlatformMigrations");
        }

        return TargetServices.Create(TargetRuntimeMode.InspectLegacy, values, logProvider, timeProvider);
    }

    /// <summary>
    /// Runs the full <c>migrate</c> in its own provider, then the inspection provider's
    /// one-shot guard, which opens its write gate.
    /// </summary>
    private async Task MigrateAndOpenAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        await fixture.MigrateAsync(
            cancellationToken,
            legacyCatalogConnectionString: services
                .GetRequiredService<IConfiguration>()["ConnectionStrings:LegacyCatalog"]);
        await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
    }

    private async Task<IReadOnlyList<string>> ReadTargetUserTablesAsync(
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT namespace.nspname || '.' || relation.relname
            FROM pg_catalog.pg_class AS relation
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE relation.relkind IN ('r', 'p')
              AND namespace.nspname NOT LIKE 'pg_%'
              AND namespace.nspname <> 'information_schema'
            ORDER BY namespace.nspname, relation.relname;
            """;

        return await ReadLinesAsync(fixture.TargetAdminConnectionString, sql, cancellationToken);
    }

    private async Task<string> CaptureTargetShapeAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT format(
                '%s|%s|%s|%s|%s',
                namespace.nspname,
                relation.relname,
                attribute.attname,
                pg_catalog.format_type(attribute.atttypid, attribute.atttypmod),
                attribute.attnotnull)
            FROM pg_catalog.pg_attribute AS attribute
            JOIN pg_catalog.pg_class AS relation ON relation.oid = attribute.attrelid
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'grimoire_platform'
              AND relation.relkind IN ('r', 'p')
              AND attribute.attnum > 0
              AND NOT attribute.attisdropped
            UNION ALL
            SELECT pg_catalog.pg_get_indexdef(index_value.indexrelid)
            FROM pg_catalog.pg_index AS index_value
            JOIN pg_catalog.pg_class AS relation ON relation.oid = index_value.indrelid
            JOIN pg_catalog.pg_namespace AS namespace ON namespace.oid = relation.relnamespace
            WHERE namespace.nspname = 'grimoire_platform';
            """;

        var lines = await ReadLinesAsync(fixture.TargetAdminConnectionString, sql, cancellationToken);
        var canonical = string.Concat(lines.Order(StringComparer.Ordinal).Select(static line => line + "\n"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)));
    }

    private async Task<long> CountTargetVerificationsAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.TargetAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT count(*) FROM grimoire_platform.legacy_catalog_verifications;",
            connection);
        return (long)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private async Task ExecuteLegacyAdminAsync(string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(fixture.LegacyAdminConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteTargetCommandAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteApplicationCommandAsync(
        ILegacyCatalogConnectionProvider connectionProvider,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = await connectionProvider
            .GetRequiredDataSource()
            .OpenConnectionAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<string>> ReadLinesAsync(
        string connectionString,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var lines = new List<string>();
        while (await reader.ReadAsync(cancellationToken))
        {
            lines.Add(reader.GetString(0));
        }

        return lines;
    }

    private static async Task AssertSingleSearchResultAsync(
        ICatalogReader reader,
        string query,
        string expectedName,
        CancellationToken cancellationToken)
    {
        var page = await reader.ListAsync(query, 1, cancellationToken);
        var item = Assert.Single(page.Items);
        Assert.Equal(expectedName, item.Name);
    }

    private static void AssertInspectionLogRedacted(
        CapturedLogEntry entry,
        string? expectedConnectionIdentity,
        string connectionString)
    {
        Assert.NotNull(expectedConnectionIdentity);
        Assert.Matches("^[0-9a-f]{64}$", expectedConnectionIdentity);
        Assert.True(entry.Properties.TryGetValue("connectionIdentity", out var loggedIdentity));
        Assert.Equal(expectedConnectionIdentity, loggedIdentity?.ToString());
        Assert.Contains(expectedConnectionIdentity, entry.SearchableText, StringComparison.Ordinal);

        var connection = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.DoesNotContain(connection.Host!, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(connection.Database!, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(connection.Username!, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(connection.Password!, entry.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(connectionString, entry.SearchableText, StringComparison.Ordinal);
    }

    private static void AssertRejectedByGuard(Exception exception)
    {
        // The app-side guard refused the command; it never reached PostgreSQL.
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is ReadOnlyCommandRejectedException)
            {
                Assert.DoesNotContain("catalog_", current.Message, StringComparison.Ordinal);
                return;
            }

            Assert.IsNotType<PostgresException>(current);
        }

        Assert.Fail($"Expected the read-only command guard, got {exception.GetType().Name}.");
    }

    private sealed class CommandCreationCountingInterceptor : DbCommandInterceptor
    {
        private int _commandsCreated;

        public int CommandsCreated => Volatile.Read(ref _commandsCreated);

        public override InterceptionResult<DbCommand> CommandCreating(
            CommandCorrelatedEventData eventData,
            InterceptionResult<DbCommand> result)
        {
            Interlocked.Increment(ref _commandsCreated);
            return result;
        }
    }
}
