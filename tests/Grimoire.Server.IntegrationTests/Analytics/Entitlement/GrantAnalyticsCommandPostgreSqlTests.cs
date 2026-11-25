using Grimoire.Server.Features.Accounts.Contracts;
using Grimoire.Server.Features.Analytics.Internal.Entitlement;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Analytics.Entitlement;

/// <summary>
/// The <c>grant-analytics</c> work and the Accounts product-tier grant against PostgreSQL 16,
/// run as the web role behind the one-shot guard the way the mode runs them: the guard, then
/// the command, with any exception becoming exit <c>1</c> at the process boundary. A grant
/// exits <c>0</c> (granted, or already premium with nothing written), an unknown email exits
/// <c>2</c> with nothing changed, and a guard or identity-shape refusal exits <c>1</c> before
/// any write.
/// </summary>
[Collection(AnalyticsEntitlementPostgreSqlTestGroup.Name)]
public sealed class GrantAnalyticsCommandPostgreSqlTests(PostgreSqlFixture fixture)
{
    private const string Email = "Grant.Owner@Example.Test";
    private const RuntimeMode GuardedMode = RuntimeMode.GrantAnalytics;
    private static readonly Guid UserId = Guid.Parse("70000000-0000-0000-0000-000000000001");
    private static readonly Guid OtherUserId = Guid.Parse("70000000-0000-0000-0000-000000000002");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// "Grant analytics from the command line": the first run sets <c>premium</c> on an
    /// unconfirmed user found by normalized email and exits <c>0</c>, leaving administrator
    /// status and confirmation as they were; the second writes nothing and exits <c>0</c>.
    /// Each run logs its outcome with the internal identifier and never the email.
    /// </summary>
    [Fact]
    public async Task GrantsPremiumOnceAndThenWritesNothing()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation, confirmed: false, isAdmin: true);
        await AccountAccessTestData.InsertUserAsync(fixture, OtherUserId, "other.owner@example.test", Cancellation);

        var logs = new TestLogCollectorProvider();
        var first = await RunModeAsync(fixture.ServerSettings(), "  grant.owner@EXAMPLE.test ", logs);

        Assert.Equal(0, first.ExitCode);
        Assert.Null(first.Failure);
        Assert.Equal(
            $"{UserId}|premium|true|true,{OtherUserId}|free|false|false",
            await AccessAsync());
        var granted = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2070);
        Assert.Equal(LogLevel.Information, granted.Level);
        Assert.Equal("granted", granted.Properties["outcome"]);
        Assert.Equal("grant_analytics", granted.Properties["route"]);
        Assert.Equal(UserId, granted.Properties["userId"]);
        AssertNoEmailLogged(logs);

        var after = await fixture.DumpDatabaseAsync(Cancellation);
        var rerunLogs = new TestLogCollectorProvider();
        var second = await RunModeAsync(fixture.ServerSettings(), Email, rerunLogs);

        Assert.Equal(0, second.ExitCode);
        Assert.Equal(after, await fixture.DumpDatabaseAsync(Cancellation));
        var unchanged = Assert.Single(rerunLogs.Entries, static entry => entry.EventId.Id == 2071);
        Assert.Equal("unchanged", unchanged.Properties["outcome"]);
        Assert.Equal(UserId, unchanged.Properties["userId"]);
        Assert.DoesNotContain(rerunLogs.Entries, static entry => entry.EventId.Id == 2070);
        AssertNoEmailLogged(rerunLogs);
    }

    /// <summary>
    /// "Grant analytics for an unknown email": an address with no account, or one that fails
    /// the email rules, exits <c>2</c>, creates no user, and changes nothing.
    /// </summary>
    [Theory]
    [InlineData("nobody@example.test")]
    [InlineData("not an address")]
    public async Task UnknownEmailExitsTwoAndChangesNothing(string email)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        var logs = new TestLogCollectorProvider();

        var result = await RunModeAsync(fixture.ServerSettings(), email, logs);

        Assert.Equal(2, result.ExitCode);
        Assert.Null(result.Failure);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var missing = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 2072);
        Assert.Equal(LogLevel.Warning, missing.Level);
        Assert.Equal("user_not_found", missing.Properties["outcome"]);
        Assert.False(missing.Properties.ContainsKey("userId"));
        Assert.All(logs.Entries, entry =>
            Assert.DoesNotContain(email, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
    }

    public enum GuardRefusal
    {
        CleanDatabaseWithoutMarker,
        TablesWithoutMarker
    }

    /// <summary>
    /// "Run the grant against an unmarked database": the guard refuses before the write gate
    /// opens, the run exits <c>1</c>, and the database is byte-identical.
    /// </summary>
    [Theory]
    [InlineData(GuardRefusal.CleanDatabaseWithoutMarker, DatabaseRefusalReasons.MarkerMissing)]
    [InlineData(GuardRefusal.TablesWithoutMarker, DatabaseRefusalReasons.UnmarkedPublicSchema)]
    public async Task GuardRefusalExitsOneBeforeAnyWrite(GuardRefusal refusal, string reason)
    {
        await fixture.ResetAsync(Cancellation);
        if (refusal == GuardRefusal.TablesWithoutMarker)
        {
            await fixture.MigrateAsync(Cancellation);
            await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation);
            await fixture.ExecuteAdminAsync("DELETE FROM grimoire_platform.database_marker;", Cancellation);
        }

        var before = await fixture.DumpDatabaseAsync(Cancellation);
        var logs = new TestLogCollectorProvider();

        var result = await RunModeAsync(fixture.ServerSettings(), Email, logs);

        Assert.Equal(1, result.ExitCode);
        Assert.Equal(reason, Assert.IsType<DatabaseRefusedException>(result.Failure).Reason);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        AssertNoGrantEvent(logs);
    }

    /// <summary>
    /// After the guard passes, the grant still verifies the marker's manifest version and the
    /// identity shape read-only before it reads or writes a user; a mismatch exits <c>1</c>
    /// and writes nothing.
    /// </summary>
    [Theory]
    [InlineData("ALTER TABLE public.users ADD COLUMN nickname text;", DatabaseRefusalReasons.IdentityShapeMismatch, "column")]
    [InlineData(
        "CREATE FUNCTION public.users_noop() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN NEW; END$$; " +
        "CREATE TRIGGER users_noop BEFORE UPDATE ON public.users FOR EACH ROW EXECUTE FUNCTION public.users_noop();",
        DatabaseRefusalReasons.IdentityShapeMismatch,
        "trigger")]
    [InlineData(
        "UPDATE grimoire_platform.database_marker SET manifest_version = 'v0';",
        DatabaseRefusalReasons.MarkerVersionUnsupported,
        "marker")]
    public async Task IdentityShapeRefusalExitsOneBeforeAnyWrite(string driftSql, string reason, string objectClass)
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation);
        await fixture.ExecuteAdminAsync(driftSql, Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);
        var logs = new TestLogCollectorProvider();

        var result = await RunModeAsync(fixture.ServerSettings(), Email, logs);

        Assert.Equal(1, result.ExitCode);
        var refused = Assert.IsType<DatabaseRefusedException>(result.Failure);
        Assert.Equal(reason, refused.Reason);
        Assert.Equal(objectClass, refused.ObjectClass);
        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
        var logged = Assert.Single(logs.Entries, static entry => entry.EventId.Id == 1205);
        Assert.Contains($"reason={reason}", logged.SearchableText, StringComparison.Ordinal);
        AssertNoGrantEvent(logs);
    }

    /// <summary>A database the run cannot reach is a process failure: exit <c>1</c>.</summary>
    [Fact]
    public async Task UnreachableDatabaseExitsOne()
    {
        var settings = fixture.ServerSettings();
        settings["ConnectionStrings:Platform"] =
            "Host=127.0.0.1;Port=1;Database=unused;Username=unused;Password=unused;Timeout=1;Command Timeout=1";
        var logs = new TestLogCollectorProvider();

        var result = await RunModeAsync(settings, Email, logs);

        Assert.Equal(1, result.ExitCode);
        Assert.NotNull(result.Failure);
        AssertNoGrantEvent(logs);
    }

    /// <summary>
    /// The grant runs only in the <c>grant-analytics</c> mode after the guard opened the write
    /// gate: not in web mode with an open readiness gate, not in another writing one-shot mode
    /// whose guard has opened its gate, and not before the guard has run. An unknown tier is
    /// refused before anything is read. None of them writes.
    /// </summary>
    [Fact]
    public async Task TheGrantRunsOnlyBehindTheGuardInItsOwnMode()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await AccountAccessTestData.InsertUserAsync(fixture, UserId, Email, Cancellation);
        var before = await fixture.DumpDatabaseAsync(Cancellation);

        await using (var web = ServerServices.Create(RuntimeMode.Web, fixture.ServerSettings()))
        {
            var snapshot = await web.GetRequiredService<ReadinessMonitor>().CheckNowAsync(Cancellation);
            Assert.Equal(ReadinessState.Open, snapshot.State);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                web.GetRequiredService<IProductTierGrantCommand>().RunAsync(Email, ProductTiers.Premium, Cancellation));
        }

        await using (var promotion = ServerServices.Create(RuntimeMode.PromoteAdmin, fixture.ServerSettings()))
        {
            await promotion.GetRequiredService<OneShotGuard>().RunAsync(Cancellation);
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                promotion.GetRequiredService<IProductTierGrantCommand>().RunAsync(Email, ProductTiers.Premium, Cancellation));
        }

        await using (var unguarded = ServerServices.Create(GuardedMode, fixture.ServerSettings()))
        {
            var grants = unguarded.GetRequiredService<IProductTierGrantCommand>();
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                grants.RunAsync(Email, ProductTiers.Premium, Cancellation));
            await Assert.ThrowsAsync<ArgumentException>(() => grants.RunAsync(Email, "gold", Cancellation));
        }

        Assert.Equal(before, await fixture.DumpDatabaseAsync(Cancellation));
    }

    /// <summary>
    /// The mode's two steps as the process runs them: the one-shot guard, then the command.
    /// Any exception reaches the process boundary, which reports it and exits <c>1</c>.
    /// </summary>
    private static async Task<(int ExitCode, Exception? Failure)> RunModeAsync(
        IReadOnlyDictionary<string, string?> settings,
        string email,
        TestLogCollectorProvider logs)
    {
        await using var services = ServerServices.Create(GuardedMode, settings, logs);
        try
        {
            await services.GetRequiredService<OneShotGuard>().RunAsync(Cancellation);
            return (await services.GetRequiredService<GrantAnalyticsCommand>().RunAsync(email, Cancellation), null);
        }
        catch (Exception exception)
        {
            return (1, exception);
        }
    }

    private Task<string> AccessAsync() =>
        fixture.ScalarAdminAsync<string>(
            "SELECT string_agg(id::text || '|' || product_tier || '|' || is_admin::text || '|' || (confirmed_at IS NULL)::text, ',' ORDER BY id) " +
            "FROM public.users",
            Cancellation);

    private static void AssertNoGrantEvent(TestLogCollectorProvider logs)
    {
        Assert.DoesNotContain(logs.Entries, static entry => entry.EventId.Id is >= 2070 and <= 2079 or 1413);
    }

    private static void AssertNoEmailLogged(TestLogCollectorProvider logs)
    {
        Assert.All(logs.Entries, static entry =>
            Assert.DoesNotContain(Email, entry.SearchableText, StringComparison.OrdinalIgnoreCase));
    }
}
