using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// The v2 legacy catalog shape against the shared fixture: extension and privilege
/// classes, the read-time <c>42501</c> mapping, Phoenix's decisive-import readiness
/// rule, and the five-second state cache.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class LegacyCatalogV2PostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly DateTimeOffset ClockStart =
        new(2026, 11, 17, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task FixtureFingerprintEqualsTheV2Manifest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = CreateServices();

        var shape = await services
            .GetRequiredService<ILegacyCatalogShapeProbe>()
            .InspectAsync(cancellationToken);

        Assert.Equal(LegacyCatalogShapeState.Compatible, shape.State);
        Assert.Equal("required_shape_compatible", shape.Reason);
        Assert.Null(shape.ObjectClass);
        Assert.Equal("v2", shape.ManifestVersion);
        Assert.Equal(LegacyCatalogShape.ExpectedFingerprint, shape.ExpectedFingerprint);
        Assert.Equal(shape.ExpectedFingerprint, shape.ObservedFingerprint);
    }

    [Theory]
    [InlineData("DROP EXTENSION fuzzystrmatch;", "required_extension_incompatible")]
    [InlineData(
        "CREATE SCHEMA relocated; ALTER EXTENSION fuzzystrmatch SET SCHEMA relocated;",
        "required_extension_incompatible")]
    public async Task MissingOrRelocatedExtensionIsAnExtensionRefusal(string sql, string reason)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await fixture.ExecuteLegacyAdminAsync(sql, cancellationToken);
        await using var services = CreateServices();

        var shape = await services
            .GetRequiredService<ILegacyCatalogShapeProbe>()
            .InspectAsync(cancellationToken);

        Assert.Equal(LegacyCatalogShapeState.Incompatible, shape.State);
        Assert.Equal("extension", shape.ObjectClass);
        Assert.Equal(reason, shape.Reason);
        Assert.NotEqual(shape.ExpectedFingerprint, shape.ObservedFingerprint);
    }

    [Theory]
    [InlineData("public.similarity(text, text)")]
    [InlineData("public.word_similarity(text, text)")]
    [InlineData("public.levenshtein_less_equal(text, text, integer)")]
    public async Task RevokedFunctionExecuteIsAPrivilegeRefusalWithAMatchingFingerprint(
        string signature)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await fixture.ExecuteLegacyAdminAsync(
            $"REVOKE EXECUTE ON FUNCTION {signature} FROM PUBLIC, legacy_reader, legacy_reader_alternate;",
            cancellationToken);
        await using var services = CreateServices();

        var shape = await services
            .GetRequiredService<ILegacyCatalogShapeProbe>()
            .InspectAsync(cancellationToken);

        Assert.Equal(LegacyCatalogShapeState.Incompatible, shape.State);
        Assert.Equal("privilege", shape.ObjectClass);
        Assert.Equal("required_privilege_missing", shape.Reason);
        // Privileges are not part of the shape: the fingerprint still matches.
        Assert.Equal(shape.ExpectedFingerprint, shape.ObservedFingerprint);
    }

    /// <summary>
    /// Without USAGE on <c>public</c>, name resolution through <c>to_regclass</c> or
    /// <c>to_regprocedure</c> would raise <c>42501</c> and read as a connection failure.
    /// The probe resolves through the catalogs instead, so it is a privilege refusal. Each
    /// test recreates the fixture databases, so the revocation does not leak.
    /// </summary>
    [Fact]
    public async Task MissingSchemaUsageIsAPrivilegeRefusalNotAConnectionFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await fixture.ExecuteLegacyAdminAsync(
            "REVOKE USAGE ON SCHEMA public FROM PUBLIC, legacy_reader, legacy_reader_alternate;",
            cancellationToken);
        await using var services = CreateServices();

        var shape = await services
            .GetRequiredService<ILegacyCatalogShapeProbe>()
            .InspectAsync(cancellationToken);

        Assert.Equal(LegacyCatalogShapeState.Incompatible, shape.State);
        Assert.Equal("privilege", shape.ObjectClass);
        Assert.Equal("required_privilege_missing", shape.Reason);
        Assert.Equal(shape.ExpectedFingerprint, shape.ObservedFingerprint);
    }

    /// <summary>
    /// The recorded verification vouches only for the manifest version it was made
    /// under: an older version gates readiness to <c>verification</c> and reads refuse.
    /// </summary>
    [Fact]
    public async Task OutdatedVerificationManifestVersionRequiresVerification()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = CreateServices();
        await MigrateAndInspectAsync(services, cancellationToken);
        Assert.Equal(
            CatalogState.Available,
            (await services.GetRequiredService<ICatalogReadiness>().GetAsync(cancellationToken)).State);

        // The verification row is part of the cache key, so no clock advance is needed.
        await fixture.SetVerificationManifestVersionAsMigratorAsync("v1", cancellationToken);

        var snapshot = await services
            .GetRequiredService<ICatalogReadiness>()
            .GetAsync(cancellationToken);
        var observed = await services
            .GetRequiredService<ICatalogStateProbe>()
            .ObserveAsync(cancellationToken);

        Assert.Equal(CatalogState.Incompatible, snapshot.State);
        Assert.Equal("legacy_catalog_verification_required", snapshot.Reason);
        Assert.Equal(CatalogState.Incompatible, observed.State);
        Assert.Equal("legacy_catalog_verification_required", observed.Reason);
        Assert.Equal("verification", observed.ObjectClass);
    }

    [Fact]
    public async Task MissingExtensionIsReportedBeforeMissingPrivilege()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.MissingPrivilege, cancellationToken);
        await fixture.ExecuteLegacyAdminAsync("DROP EXTENSION fuzzystrmatch;", cancellationToken);
        await using var services = CreateServices();

        var shape = await services
            .GetRequiredService<ILegacyCatalogShapeProbe>()
            .InspectAsync(cancellationToken);

        Assert.Equal("extension", shape.ObjectClass);
    }

    [Fact]
    public async Task PrivilegeLostAfterInspectionMakesReadsUnavailableNotFailed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var clock = new ManualTimeProvider(ClockStart);
        await using var services = CreateServices(clock);
        await MigrateAndInspectAsync(services, cancellationToken);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();
        Assert.Equal(
            CatalogState.Available,
            (await services.GetRequiredService<ICatalogReadiness>().GetAsync(cancellationToken)).State);
        Assert.NotEmpty((await BrowseFirstPageAsync(services, cancellationToken)).Data);

        await fixture.ExecuteLegacyAdminAsync(
            "REVOKE SELECT ON TABLE public.catalog_prints FROM legacy_reader;",
            cancellationToken);

        // The cached state still says available, so the read itself meets 42501.
        var failure = await Assert.ThrowsAsync<CatalogReadUnavailableException>(() =>
            BrowseFirstPageAsync(services, cancellationToken));
        Assert.Equal(CatalogState.Incompatible, failure.State);
        Assert.Equal(CatalogReadFailures.PrivilegeDeniedReason, failure.Reason);

        // The failure dropped the cache: the next observation sees the shape refusal
        // without waiting for expiry.
        var observed = await stateProbe.ObserveAsync(cancellationToken);
        Assert.Equal(CatalogState.Incompatible, observed.State);
        Assert.Equal("required_privilege_missing", observed.Reason);
        Assert.Equal("privilege", observed.ObjectClass);
    }

    [Fact]
    public void PrivilegeClassificationWalksWrappedExceptions()
    {
        var denied = new Npgsql.PostgresException(
            "permission denied for table catalog_prints",
            "ERROR",
            "ERROR",
            Npgsql.PostgresErrorCodes.InsufficientPrivilege);
        var other = new Npgsql.PostgresException(
            "relation does not exist",
            "ERROR",
            "ERROR",
            Npgsql.PostgresErrorCodes.UndefinedTable);

        Assert.True(CatalogReadFailures.IsPrivilegeDenied(denied));
        Assert.True(CatalogReadFailures.IsPrivilegeDenied(
            new InvalidOperationException("wrapped", denied)));
        Assert.True(CatalogReadFailures.IsPrivilegeDenied(
            new AggregateException(new TimeoutException(), denied)));
        Assert.False(CatalogReadFailures.IsPrivilegeDenied(other));
        Assert.False(CatalogReadFailures.IsPrivilegeDenied(new InvalidOperationException()));
        Assert.False(CatalogReadFailures.IsPrivilegeDenied(null));
    }

    [Fact]
    public async Task DecisiveImportFollowsPhoenixNullsFirstOrderingForBothReadinessRules()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var clock = new ManualTimeProvider(ClockStart);
        await using var services = CreateServices(clock);
        await MigrateAndInspectAsync(services, cancellationToken);
        var readiness = services.GetRequiredService<ICatalogReadiness>();

        // ...0002 (finished_at NULL, full selection) outranks ...0004 (finished later
        // than every other row, partial selection) only under NULLS FIRST.
        Assert.Equal(
            new CatalogReadinessSnapshot(CatalogState.Available, "catalog_available", true, true),
            await readiness.GetAsync(cancellationToken));

        await NextObservationAsync(
            clock,
            "DELETE FROM public.catalog_imports WHERE id = '10000000-0000-0000-0000-000000000002';",
            cancellationToken);
        Assert.Equal(
            new CatalogReadinessSnapshot(CatalogState.Available, "catalog_available", true, false),
            await readiness.GetAsync(cancellationToken));

        // Started, failed, and skipped rows never decide, even when newer.
        await NextObservationAsync(
            clock,
            "UPDATE public.catalog_imports SET set_count = 0 WHERE id = '10000000-0000-0000-0000-000000000004';",
            cancellationToken);
        Assert.Equal(
            new CatalogReadinessSnapshot(CatalogState.NotReady, "catalog_import_not_ready", false, false),
            await readiness.GetAsync(cancellationToken));

        await NextObservationAsync(
            clock,
            "DELETE FROM public.catalog_imports WHERE status = 'completed' AND provider = 'scryfall';",
            cancellationToken);
        Assert.Equal(
            new CatalogReadinessSnapshot(CatalogState.NotReady, "catalog_import_not_ready", false, false),
            await readiness.GetAsync(cancellationToken));
    }

    [Fact]
    public async Task CompletedImportWithoutConceptRowsIsAvailableAndEmpty()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await fixture.ExecuteLegacyAdminAsync(
            "DELETE FROM public.catalog_oracle_cards;",
            cancellationToken);
        await using var services = CreateServices();
        await MigrateAndInspectAsync(services, cancellationToken);

        var snapshot = await services
            .GetRequiredService<ICatalogReadiness>()
            .GetAsync(cancellationToken);
        var page = await BrowseFirstPageAsync(services, cancellationToken);

        Assert.Equal(CatalogState.Available, snapshot.State);
        Assert.True(snapshot.CommanderReady);
        Assert.Empty(page.Data);
        Assert.Equal(0, page.Meta.TotalEntries);
        Assert.False(page.Meta.HasMore);
    }

    [Fact]
    public async Task ReadinessIsUnavailableWithoutAVerifiedConnectionButKeepsImportFacts()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        await using var services = CreateServices();
        await MigrateAndOpenAsync(services, cancellationToken);

        var snapshot = await services
            .GetRequiredService<ICatalogReadiness>()
            .GetAsync(cancellationToken);

        Assert.Equal(CatalogState.Incompatible, snapshot.State);
        Assert.Equal("legacy_catalog_verification_required", snapshot.Reason);
        Assert.True(snapshot.GeneralReady);
        Assert.True(snapshot.CommanderReady);
    }

    [Fact]
    public async Task StateCacheHoldsEveryOutcomeForFiveSecondsOnTheInjectedClock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var clock = new ManualTimeProvider(ClockStart);
        await using var services = CreateServices(clock);
        await MigrateAndInspectAsync(services, cancellationToken);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();
        var readiness = services.GetRequiredService<ICatalogReadiness>();

        Assert.Equal(CatalogState.Available, (await stateProbe.ObserveAsync(cancellationToken)).State);
        await fixture.SetLatestImportReadyAsync(ready: false, cancellationToken);

        clock.Advance(CatalogReadiness.CacheLifetime - TimeSpan.FromMilliseconds(1));
        Assert.Equal(CatalogState.Available, (await stateProbe.ObserveAsync(cancellationToken)).State);
        Assert.Equal(CatalogState.Available, (await readiness.GetAsync(cancellationToken)).State);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(CatalogState.NotReady, (await stateProbe.ObserveAsync(cancellationToken)).State);

        // Refusals are cached too.
        await fixture.SetLatestImportReadyAsync(ready: true, cancellationToken);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(CatalogState.NotReady, (await readiness.GetAsync(cancellationToken)).State);

        // A clock that moves backwards does not extend an entry.
        clock.Advance(TimeSpan.FromSeconds(-10));
        Assert.Equal(CatalogState.Available, (await readiness.GetAsync(cancellationToken)).State);
    }

    [Fact]
    public async Task VerificationRowChangesBypassTheStateCache()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Ready, cancellationToken);
        var clock = new ManualTimeProvider(ClockStart);
        await using var services = CreateServices(clock);
        await MigrateAndOpenAsync(services, cancellationToken);
        var stateProbe = services.GetRequiredService<ICatalogStateProbe>();

        var beforeInspection = await stateProbe.ObserveAsync(cancellationToken);
        await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);
        var afterInspection = await stateProbe.ObserveAsync(cancellationToken);

        Assert.Equal("legacy_catalog_verification_required", beforeInspection.Reason);
        Assert.Equal(CatalogState.Available, afterInspection.State);
    }

    private ServiceProvider CreateServices(TimeProvider? timeProvider = null)
    {
        var values = fixture.TargetSettings(fixture.LegacyReaderBaseConnectionString);
        values["ConnectionStrings:Platform"] = fixture.TargetWebConnectionString;
        values["ConnectionStrings:PlatformMigrations"] = fixture.TargetMigratorConnectionString;
        return TargetServices.Create(TargetRuntimeMode.InspectLegacy, values, timeProvider: timeProvider);
    }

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

    private async Task MigrateAndInspectAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        await MigrateAndOpenAsync(services, cancellationToken);
        var inspection = await services
            .GetRequiredService<ILegacyCatalogInspectionRunner>()
            .RunAsync(cancellationToken);
        Assert.True(inspection.VerificationRecorded);
    }

    /// <summary>The first browse page from the registered read service.</summary>
    private static Task<CatalogSearchResponse> BrowseFirstPageAsync(
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        return services
            .GetRequiredService<ICatalogReadService>()
            .SearchAsync(
                new CatalogSearchRequest(Query: null, Page: 1, Sets: [], Rarities: [], Colors: [], Types: []),
                DisplayLocales.EnglishUnitedStates,
                cancellationToken);
    }

    private async Task NextObservationAsync(
        ManualTimeProvider clock,
        string legacySql,
        CancellationToken cancellationToken)
    {
        await fixture.ExecuteLegacyAdminAsync(legacySql, cancellationToken);
        clock.Advance(CatalogReadiness.CacheLifetime);
    }
}
