using Grimoire.Server.Configuration;
using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Accounts.Internal.Access;
using Grimoire.Server.Features.Accounts.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.TargetDatabase;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// The Accounts access service and the <c>promote-admin</c> one-shot mode against
/// PostgreSQL 16 (design Decisions 4, 13, and 17): the guard refuses before any write
/// and leaves the database byte-identical, a passing guard lets the promotion write as
/// the web role, and the final-administrator guard holds under concurrent demotions.
/// </summary>
[Collection(PersistencePostgreSqlTestGroup.Name)]
public sealed class AccountAccessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Email = "Promotion.Owner@Example.Test";
    private static readonly Guid UserId = Guid.Parse("40000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherUserId = Guid.Parse("40000000-0000-0000-0000-000000000002");

    public enum GuardRefusal
    {
        CleanDatabaseWithoutMarker,
        AdoptedTablesWithoutMarker,
        PhoenixShapedDatabase
    }

    /// <summary>
    /// The guard refuses each database before the write gate opens, and the run changes
    /// nothing: the dump after equals the dump before, user rows included.
    /// </summary>
    [Theory]
    [InlineData(GuardRefusal.CleanDatabaseWithoutMarker, TargetDatabaseRefusalReasons.MarkerMissing)]
    [InlineData(GuardRefusal.AdoptedTablesWithoutMarker, TargetDatabaseRefusalReasons.AdoptedTablesUnmarked)]
    [InlineData(GuardRefusal.PhoenixShapedDatabase, TargetDatabaseRefusalReasons.PhoenixMarkers)]
    public async Task RefusedGuardLeavesTheDatabaseByteIdentical(GuardRefusal refusal, string reason)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        var email = Email;
        switch (refusal)
        {
            case GuardRefusal.AdoptedTablesWithoutMarker:
                await fixture.MigrateAsync(cancellationToken);
                await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken);
                await fixture.ExecuteTargetAdminAsync(
                    "DELETE FROM grimoire_platform.target_database_marker;",
                    cancellationToken);
                break;
            case GuardRefusal.PhoenixShapedDatabase:
                await fixture.CreatePhoenixIdentityAsync(cancellationToken);
                email = "identity-sentinel-low@example.invalid";
                break;
        }

        var before = await fixture.DumpTargetAsync(cancellationToken);
        var logs = new TestLogCollectorProvider();

        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings(), logs);
        var refused = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            AccountAccessTestData.RunPromoteAdminAsync(services, email, cancellationToken));

        Assert.Equal(reason, refused.Reason);
        Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
        var logged = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1205);
        Assert.Contains("route=promote_admin", logged.SearchableText, StringComparison.Ordinal);
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id == 1412);
    }

    /// <summary>A restored copy fails the marker binding until it is re-stamped.</summary>
    [Fact]
    public async Task RestoredCopyIsRefusedWithoutAChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken);
        var settings = await fixture.RestoreTargetCopyAsync(cancellationToken);
        var before = await fixture.DumpRestoredTargetAsync(cancellationToken);

        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, settings);
        var refused = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            AccountAccessTestData.RunPromoteAdminAsync(services, Email, cancellationToken));

        Assert.Equal(TargetDatabaseRefusalReasons.MarkerMismatch, refused.Reason);
        Assert.False(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        Assert.Equal(before, await fixture.DumpRestoredTargetAsync(cancellationToken));
    }

    /// <summary>
    /// After the guard passes, the promotion still verifies the marker's manifest
    /// version and the adopted shape before writing <c>public.users</c>, as web readiness
    /// does, and a mismatch writes nothing.
    /// </summary>
    [Theory]
    [InlineData("ALTER TABLE public.users ADD COLUMN nickname text;", TargetDatabaseRefusalReasons.IdentityShapeMismatch, "column")]
    [InlineData(
        "CREATE FUNCTION public.users_noop() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN NEW; END$$; " +
        "CREATE TRIGGER users_noop BEFORE UPDATE ON public.users FOR EACH ROW EXECUTE FUNCTION public.users_noop();",
        TargetDatabaseRefusalReasons.IdentityShapeMismatch,
        "trigger")]
    [InlineData(
        "UPDATE grimoire_platform.target_database_marker SET manifest_version = 'v0';",
        TargetDatabaseRefusalReasons.MarkerVersionUnsupported,
        "marker")]
    public async Task MismatchedShapeOrManifestVersionIsRefusedBeforeTheWrite(
        string driftSql,
        string reason,
        string objectClass)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken);
        await fixture.ExecuteTargetAdminAsync(driftSql, cancellationToken);
        var before = await fixture.DumpTargetAsync(cancellationToken);

        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());
        var refused = await Assert.ThrowsAsync<TargetDatabaseRefusedException>(() =>
            AccountAccessTestData.RunPromoteAdminAsync(services, Email, cancellationToken));

        Assert.Equal(reason, refused.Reason);
        Assert.Equal(objectClass, refused.ObjectClass);
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));
    }

    /// <summary>
    /// With only the web-role connection configured, a passing guard opens the gate and
    /// the promotion writes: the confirmed user becomes an administrator, its tier is
    /// untouched, and the outcome is logged by internal identifier only. A rerun, an
    /// unknown address, and an unconfirmed user each change nothing.
    /// </summary>
    [Fact]
    public async Task PassingGuardLetsThePromotionWriteAsTheWebRole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken);
        await AccountAccessTestData.InsertUserAsync(
            fixture,
            OtherUserId,
            "unconfirmed.owner@example.test",
            cancellationToken,
            confirmed: false);
        var settings = WebRoleOnly();
        var logs = new TestLogCollectorProvider();

        AdministratorPromotionResult promoted;
        await using (var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, settings, logs))
        {
            promoted = await AccountAccessTestData.RunPromoteAdminAsync(
                services,
                "  promotion.owner@EXAMPLE.test ",
                cancellationToken);
            Assert.True(services.GetRequiredService<ITargetReadinessGate>().IsOpen);
        }

        Assert.Equal(AdministratorPromotionOutcome.Promoted, promoted.Outcome);
        Assert.Equal(UserId, promoted.UserId);
        Assert.Equal(
            "True|free|True",
            await fixture.ScalarTargetAdminAsync<string>(
                $"SELECT is_admin::text || '|' || product_tier || '|' || (updated_at > inserted_at)::text " +
                $"FROM public.users WHERE id = '{UserId}'",
                cancellationToken),
            ignoreCase: true);
        var promotedEvent = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1412);
        Assert.Equal(LogLevel.Information, promotedEvent.Level);
        Assert.Contains("outcome=promoted", promotedEvent.SearchableText, StringComparison.Ordinal);
        Assert.Contains($"userId={UserId}", promotedEvent.SearchableText, StringComparison.Ordinal);
        AssertNoEmailLogged(logs, Email);

        var after = await fixture.DumpTargetAsync(cancellationToken);
        foreach (var (email, expected) in new[]
                 {
                     (Email, AdministratorPromotionOutcome.AlreadyAdministrator),
                     ("nobody@example.test", AdministratorPromotionOutcome.UserNotFound),
                     ("unconfirmed.owner@example.test", AdministratorPromotionOutcome.UserNotFound),
                     ("not an address", AdministratorPromotionOutcome.UserNotFound)
                 })
        {
            var rerunLogs = new TestLogCollectorProvider();
            await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, settings, rerunLogs);
            var result = await AccountAccessTestData.RunPromoteAdminAsync(services, email, cancellationToken);

            Assert.Equal(expected, result.Outcome);
            Assert.Equal(after, await fixture.DumpTargetAsync(cancellationToken));
            AssertNoEmailLogged(rerunLogs, email);
        }
    }

    /// <summary>
    /// The adopted canonical shape: after the opt-in stamps <c>adopted</c>, promotion
    /// writes the existing Phoenix user in place and keeps its identifier.
    /// </summary>
    [Fact]
    public async Task AdoptedPhoenixUserIsPromotedInPlace()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.CreatePhoenixIdentityAsync(cancellationToken);
        var identity = await fixture.ReadTargetIdentityAsync(cancellationToken);
        await fixture.MigrateAsync(cancellationToken, new TargetMigrationArguments(false, identity, null));

        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, WebRoleOnly());
        var result = await AccountAccessTestData.RunPromoteAdminAsync(
            services,
            "Identity-Sentinel-Low@Example.Invalid",
            cancellationToken);

        Assert.Equal(AdministratorPromotionOutcome.Promoted, result.Outcome);
        Assert.Equal(Guid.Parse("00000000-0000-0000-0000-000000000002"), result.UserId);
        Assert.Equal(2L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM public.users WHERE is_admin",
            cancellationToken));
    }

    /// <summary>Every context the promotion uses connects as the web role.</summary>
    [Fact]
    public async Task PromoteAdminContextsConnectAsTheWebRole()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await using var services = TargetServices.Create(TargetRuntimeMode.PromoteAdmin, fixture.TargetSettings());

        Assert.Equal(
            PersistenceConfiguration.PlatformConnectionName,
            services.GetRequiredService<TargetPlatformConnection>().ConnectionName);

        await using (var platform = await services
            .GetRequiredService<IDbContextFactory<PlatformDbContext>>()
            .CreateDbContextAsync(cancellationToken))
        {
            Assert.Equal(PostgreSqlFixture.TargetWeb, await CurrentUserAsync(platform, cancellationToken));
        }

        await using var accounts = await services
            .GetRequiredService<IDbContextFactory<AccountsDbContext>>()
            .CreateDbContextAsync(cancellationToken);
        Assert.Equal(PostgreSqlFixture.TargetWeb, await CurrentUserAsync(accounts, cancellationToken));
    }

    private static Task<string> CurrentUserAsync(DbContext context, CancellationToken cancellationToken)
    {
        return context.Database
            .SqlQueryRaw<string>("SELECT current_user::text AS \"Value\"")
            .SingleAsync(cancellationToken);
    }

    /// <summary>
    /// The final-administrator guard: the last administrator cannot be demoted, alone or
    /// with a tier change, and another administrator can be. Tier updates are validated.
    /// </summary>
    [Fact]
    public async Task FinalAdministratorGuardHoldsAndOtherAccessUpdatesApply()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken, isAdmin: true);
        var logs = new TestLogCollectorProvider();
        await using var services = await OpenWebAsync(logs, cancellationToken);
        var access = services.GetRequiredService<IAccountAccessService>();

        var before = await fixture.DumpTargetAsync(cancellationToken);
        Assert.Equal(
            AccountAccessOutcome.FinalAdministrator,
            await access.UpdateAsync(UserId, new AccountAccessChange(IsAdministrator: false), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.FinalAdministrator,
            await access.UpdateAsync(UserId, new AccountAccessChange(false, ProductTiers.Premium), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.UnknownProductTier,
            await access.UpdateAsync(UserId, new AccountAccessChange(ProductTier: "gold"), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.UserNotFound,
            await access.UpdateAsync(Guid.NewGuid(), new AccountAccessChange(true), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.Unchanged,
            await access.UpdateAsync(UserId, new AccountAccessChange(true, ProductTiers.Free), cancellationToken));
        Assert.Equal(before, await fixture.DumpTargetAsync(cancellationToken));

        await AccountAccessTestData.InsertUserAsync(fixture, OtherUserId, "second.admin@example.test", cancellationToken);
        Assert.Equal(
            AccountAccessOutcome.Updated,
            await access.UpdateAsync(OtherUserId, new AccountAccessChange(true, ProductTiers.Premium), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.Updated,
            await access.UpdateAsync(UserId, new AccountAccessChange(IsAdministrator: false), cancellationToken));
        Assert.Equal(
            AccountAccessOutcome.FinalAdministrator,
            await access.UpdateAsync(OtherUserId, new AccountAccessChange(IsAdministrator: false), cancellationToken));

        Assert.Equal(
            $"{OtherUserId}|premium",
            await fixture.ScalarTargetAdminAsync<string>(
                "SELECT string_agg(id::text || '|' || product_tier, ',') FROM public.users WHERE is_admin",
                cancellationToken));
        Assert.Contains(logs.Entries, static entry =>
            entry.EventId.Id == 1413 && entry.SearchableText.Contains("outcome=final_administrator", StringComparison.Ordinal));
        AssertNoEmailLogged(logs, Email);
    }

    /// <summary>
    /// Two concurrent updates each demote one of the last two administrators. Both are
    /// held at the administrators lock before either counts (the test holds the lock
    /// until both wait on it), and when it is released exactly one succeeds.
    /// </summary>
    [Fact]
    public async Task ConcurrentDemotionsOfTheLastTwoAdministratorsLeaveOne()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await fixture.ResetAsync(LegacySchemaVariant.Absent, cancellationToken);
        await fixture.MigrateAsync(cancellationToken);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, cancellationToken, isAdmin: true);
        await AccountAccessTestData.InsertUserAsync(
            fixture,
            OtherUserId,
            "second.admin@example.test",
            cancellationToken,
            isAdmin: true);
        await using var services = await OpenWebAsync(null, cancellationToken);
        var access = services.GetRequiredService<IAccountAccessService>();

        Task<AccountAccessOutcome>[] demotions;
        await using (var holder = new NpgsqlConnection(fixture.TargetAdminConnectionString))
        {
            await holder.OpenAsync(cancellationToken);
            await using var transaction = await holder.BeginTransactionAsync(cancellationToken);
            await using (var hold = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))",
                holder,
                transaction))
            {
                hold.Parameters.AddWithValue("key", AccountAccessService.AdministratorsLockKey);
                await hold.ExecuteNonQueryAsync(cancellationToken);
            }

            demotions =
            [
                access.UpdateAsync(UserId, new AccountAccessChange(IsAdministrator: false), cancellationToken),
                access.UpdateAsync(OtherUserId, new AccountAccessChange(IsAdministrator: false), cancellationToken)
            ];

            await WaitForAdvisoryWaitersAsync(holder, transaction, expected: 2, cancellationToken);
            Assert.Equal(2L, await fixture.ScalarTargetAdminAsync<long>(
                "SELECT count(*) FROM public.users WHERE is_admin",
                cancellationToken));
            await transaction.CommitAsync(cancellationToken);
        }

        var outcomes = await Task.WhenAll(demotions).WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);

        Assert.Equal(
            [AccountAccessOutcome.Updated, AccountAccessOutcome.FinalAdministrator],
            outcomes.Order());
        Assert.Equal(1L, await fixture.ScalarTargetAdminAsync<long>(
            "SELECT count(*) FROM public.users WHERE is_admin",
            cancellationToken));
    }

    private Dictionary<string, string?> WebRoleOnly()
    {
        var settings = fixture.TargetSettings();
        settings["ConnectionStrings:PlatformMigrations"] = null;
        return settings;
    }

    /// <summary>A web-mode provider whose readiness gate has opened, as a web process's would.</summary>
    private async Task<ServiceProvider> OpenWebAsync(TestLogCollectorProvider? logs, CancellationToken cancellationToken)
    {
        var services = TargetServices.Create(TargetRuntimeMode.Web, fixture.TargetSettings(), logs);
        var snapshot = await services.GetRequiredService<TargetReadinessMonitor>().CheckNowAsync(cancellationToken);
        Assert.Equal(TargetReadinessState.Open, snapshot.State);
        return services;
    }

    private static async Task WaitForAdvisoryWaitersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        int expected,
        CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        while (true)
        {
            await using var command = new NpgsqlCommand(
                "SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted " +
                "AND database = (SELECT oid FROM pg_database WHERE datname = current_database())",
                connection,
                transaction);
            if ((long)(await command.ExecuteScalarAsync(limit.Token))! >= expected)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25), limit.Token);
        }
    }

    private static void AssertNoEmailLogged(TestLogCollectorProvider logs, string email)
    {
        var trimmed = email.Trim();
        Assert.All(logs.Entries, entry =>
            Assert.DoesNotContain(trimmed, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Users and the <c>promote-admin</c> run, shared by the access tests.</summary>
internal static class AccountAccessTestData
{
    public static async Task InsertUserAsync(
        PostgreSqlFixture fixture,
        Guid id,
        string email,
        CancellationToken cancellationToken,
        bool confirmed = true,
        bool isAdmin = false)
    {
        var confirmedAt = confirmed ? "'2026-01-01 00:00:00'" : "NULL";
        await fixture.ExecuteTargetAdminAsync(
            "INSERT INTO public.users (id, email, confirmed_at, is_admin, inserted_at, updated_at) " +
            $"VALUES ('{id}', '{email}', {confirmedAt}, {(isAdmin ? "true" : "false")}, " +
            "'2026-01-01 00:00:00', '2026-01-01 00:00:00');",
            cancellationToken);
    }

    /// <summary>The mode's two steps, as <c>Program</c> runs them: the guard, then the command.</summary>
    public static async Task<AdministratorPromotionResult> RunPromoteAdminAsync(
        IServiceProvider services,
        string email,
        CancellationToken cancellationToken)
    {
        await services.GetRequiredService<TargetOneShotGuard>().RunAsync(cancellationToken);
        return await services
            .GetRequiredService<IAdministratorPromotionCommand>()
            .RunAsync(email, cancellationToken);
    }
}
