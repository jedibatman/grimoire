using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using static Grimoire.Server.IntegrationTests.Analytics.Persistence.AnalyticsPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Analytics.Persistence;

/// <summary>
/// The analytics gate: available only with the marker verified and the <c>analytics</c> row
/// naming v1. A missing row is absent; another version, an unverified marker, or a failed
/// read is incompatible. The gate is not an input to application readiness.
/// </summary>
[Collection(AnalyticsPersistencePostgreSqlTestGroup.Name)]
public sealed class AnalyticsStateProbePostgreSqlTests(PostgreSqlFixture fixture)
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMigratedDatabaseBehindAVerifiedMarkerIsAvailable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var state = await guarded.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Available, AnalyticsStateReasons.Available), state);
        Assert.True(state.IsAvailable);
    }

    public static TheoryData<string?, string, string> ShapeRows() => new()
    {
        { null, nameof(AnalyticsState.Absent), AnalyticsStateReasons.ShapeAbsent },
        { "v0", nameof(AnalyticsState.Incompatible), AnalyticsStateReasons.ShapeIncompatible },
        { "v2", nameof(AnalyticsState.Incompatible), AnalyticsStateReasons.ShapeIncompatible },
        { "V1", nameof(AnalyticsState.Incompatible), AnalyticsStateReasons.ShapeIncompatible }
    };

    /// <summary>
    /// A missing or other-version <c>analytics</c> row makes analytics unavailable without
    /// a restart, and restamping it makes analytics available again: nothing is cached.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShapeRows))]
    public async Task AMissingOrOtherVersionRowMakesAnalyticsUnavailable(string? version, string state, string reason)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        var probe = guarded.GetRequiredService<IAnalyticsStateProbe>();
        Assert.True((await probe.ObserveAsync(Cancellation)).IsAvailable);

        await SetAnalyticsRowAsync(fixture, version, Cancellation);

        var observed = await probe.ObserveAsync(Cancellation);
        Assert.Equal(new AnalyticsStateResult(Enum.Parse<AnalyticsState>(state), reason), observed);
        Assert.False(observed.IsAvailable);

        await SetAnalyticsRowAsync(fixture, "v1", Cancellation);
        Assert.True((await probe.ObserveAsync(Cancellation)).IsAvailable);
    }

    /// <summary>
    /// A database with no analytics tables and no <c>analytics</c> row is absent even behind a
    /// verified marker.
    /// </summary>
    [Fact]
    public async Task ADatabaseWithoutTheAnalyticsTablesIsAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await fixture.MigrateAsync(Cancellation);
        await fixture.ExecuteMigratorAsync(
            $"DROP TABLE {string.Join(", ", AnalyticsShape.QualifiedTableNames)}; " +
            "DELETE FROM grimoire_platform.shape_versions WHERE shape = 'analytics';",
            Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var state = await guarded.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Absent, AnalyticsStateReasons.ShapeAbsent), state);
    }

    /// <summary>A database with no shape-version table yet is absent, not a probe failure.</summary>
    [Fact]
    public async Task AnUnmigratedDatabaseIsAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await using var services = CreateServices(fixture, RuntimeMode.PromoteAdmin);

        var state = await services.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Absent, AnalyticsStateReasons.ShapeAbsent), state);
    }

    /// <summary>A provider whose one-shot guard has not verified the marker keeps analytics unavailable.</summary>
    [Fact]
    public async Task AnUnverifiedMarkerKeepsAnalyticsUnavailable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var unguarded = CreateServices(fixture, RuntimeMode.PromoteAdmin);

        var state = await unguarded.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.MarkerUnverified), state);
    }

    /// <summary>A read that fails answers incompatible with the probe-failed reason instead of throwing.</summary>
    [Fact]
    public async Task AFailedReadIsIncompatible()
    {
        var probe = new AnalyticsStateProbe(new UnreachablePlatformContexts(), new OpenGate());

        var state = await probe.ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.ProbeFailed), state);
    }

    /// <summary>A caller's token cancelled before the probe starts escapes it.</summary>
    [Fact]
    public async Task AnAlreadyCancelledCallerTokenEscapes()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => guarded.GetRequiredService<IAnalyticsStateProbe>().ObserveAsync(cancelled.Token));
    }

    /// <summary>
    /// A caller's token cancelled while the shape-version read waits on the server escapes the
    /// probe: the read is blocked behind an exclusive lock on <c>shape_versions</c>, and the
    /// token is cancelled only once the probe's session is seen waiting.
    /// </summary>
    [Fact]
    public async Task ACallerCancellationDuringTheReadEscapes()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        var probe = guarded.GetRequiredService<IAnalyticsStateProbe>();
        await using var holder = new NpgsqlConnection(fixture.AdminConnectionString);
        await holder.OpenAsync(Cancellation);
        await using var hold = await holder.BeginTransactionAsync(Cancellation);
        await using (var lockTable = new NpgsqlCommand(
                         "LOCK TABLE grimoire_platform.shape_versions IN ACCESS EXCLUSIVE MODE",
                         holder,
                         hold))
        {
            await lockTable.ExecuteNonQueryAsync(Cancellation);
        }

        using var caller = new CancellationTokenSource();
        var observing = probe.ObserveAsync(caller.Token);
        await WaitForBlockedShapeVersionReadAsync();
        Assert.False(observing.IsCompleted);

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => observing);
        await hold.RollbackAsync(Cancellation);
    }

    /// <summary>
    /// A cancellation that does not come from the caller's token, such as an internal
    /// timeout, is a failed read: it answers incompatible with the probe-failed reason.
    /// </summary>
    [Fact]
    public async Task ACancellationNotFromTheCallerIsAFailedRead()
    {
        var probe = new AnalyticsStateProbe(new TimingOutPlatformContexts(), new OpenGate());

        var state = await probe.ObserveAsync(Cancellation);

        Assert.Equal(new AnalyticsStateResult(AnalyticsState.Incompatible, AnalyticsStateReasons.ProbeFailed), state);
    }

    /// <summary>Waits until a session is waiting for a lock on <c>shape_versions</c>.</summary>
    private async Task WaitForBlockedShapeVersionReadAsync()
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (await fixture.ScalarAdminAsync<long>(
                   """
                   SELECT count(*)
                   FROM pg_catalog.pg_locks
                   WHERE locktype = 'relation'
                     AND NOT granted
                     AND relation = 'grimoire_platform.shape_versions'::regclass
                   """,
                   limit.Token) == 0)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), limit.Token);
        }
    }

    /// <summary>
    /// The analytics shape is not an input to application readiness: <c>/health/ready</c>
    /// answers the same while the <c>analytics</c> row is missing or names another version,
    /// and the gate in the same host reports analytics unavailable.
    /// </summary>
    [Fact]
    public async Task ApplicationReadinessIsUnchangedWhileAnalyticsIsUnavailable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var factory = new GrimoireWebApplicationFactory(
            fixture.WebConnectionString,
            new Dictionary<string, string?> { ["Platform:ReadinessPollInterval"] = "00:00:00.100" },
            static builder => builder
                .UseEnvironment(Environments.Development)
                .ConfigureServices(static services => services.AddAnalyticsPersistence()));
        using var client = factory.CreateClient();
        var probe = factory.Services.GetRequiredService<IAnalyticsStateProbe>();
        await WaitUntilReadyAsync(factory);
        var baseline = await ReadinessAsync(client);
        Assert.Equal((HttpStatusCode.OK, "ready"), baseline);
        Assert.True((await probe.ObserveAsync(Cancellation)).IsAvailable);

        foreach (var version in new[] { null, "v0" })
        {
            await SetAnalyticsRowAsync(fixture, version, Cancellation);

            // Longer than several readiness polls, so a changed result would have been seen.
            await Task.Delay(TimeSpan.FromMilliseconds(500), Cancellation);
            Assert.Equal(baseline, await ReadinessAsync(client));
            Assert.False((await probe.ObserveAsync(Cancellation)).IsAvailable);

            await SetAnalyticsRowAsync(fixture, "v1", Cancellation);
        }
    }

    private static async Task WaitUntilReadyAsync(GrimoireWebApplicationFactory factory)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var gate = factory.Services.GetRequiredService<IReadinessGate>();
        while (!gate.IsOpen)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(50), limit.Token);
        }
    }

    private static async Task<(HttpStatusCode Status, string? Body)> ReadinessAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/health/ready", Cancellation);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancellation));
        return (response.StatusCode, body.RootElement.GetProperty("status").GetString());
    }

    private sealed class OpenGate : IReadinessGate
    {
        public bool IsOpen => true;

        public Task WhenOpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// Platform contexts whose creation is cancelled by a token of their own, as an internal
    /// timeout would be, while the caller's token stays live.
    /// </summary>
    private sealed class TimingOutPlatformContexts : IDbContextFactory<PlatformDbContext>
    {
        public PlatformDbContext CreateDbContext() => throw new InvalidOperationException("Only the asynchronous path is used.");

        public Task<PlatformDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            using var timeout = new CancellationTokenSource();
            timeout.Cancel();
            return Task.FromCanceled<PlatformDbContext>(timeout.Token);
        }
    }

    /// <summary>Platform contexts bound to a port nothing listens on, so every read fails.</summary>
    private sealed class UnreachablePlatformContexts : IDbContextFactory<PlatformDbContext>
    {
        public PlatformDbContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<PlatformDbContext>();
            PlatformDbContextOptions.Configure(
                options,
                "Host=127.0.0.1;Port=1;Database=grimoire;Username=grimoire;Password=unused;Timeout=1");
            return new PlatformDbContext(options.Options);
        }
    }
}
