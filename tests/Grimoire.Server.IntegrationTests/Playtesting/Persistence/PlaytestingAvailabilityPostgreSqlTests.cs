using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Database;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Persistence.PlaytestingPersistenceTestSupport;

namespace Grimoire.Server.IntegrationTests.Playtesting.Persistence;

/// <summary>
/// The playtesting availability probe: each of the <c>rules</c>, <c>rules_text</c>,
/// <c>decks</c>, and <c>catalog</c> rows is available at its expected version, absent when
/// missing, and incompatible at another version; an unverified marker makes all four absent.
/// Ruleset reads and writes need only <c>rules</c>, rule text needs <c>rules</c> and
/// <c>rules_text</c>, and banlist writes need <c>rules</c>, <c>decks</c>, and <c>catalog</c>.
/// Nothing is cached, and every path sets the rules text state explicitly.
/// </summary>
[Collection(PlaytestingPersistencePostgreSqlTestGroup.Name)]
public sealed class PlaytestingAvailabilityPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static readonly PlaytestingAvailability AllAvailable =
        new(PlaytestingState.Available, PlaytestingState.Available, PlaytestingState.Available)
        {
            RulesText = PlaytestingState.Available
        };

    private static readonly PlaytestingAvailability AllAbsent =
        new(PlaytestingState.Absent, PlaytestingState.Absent, PlaytestingState.Absent) { RulesText = PlaytestingState.Absent };

    private static readonly PlaytestingAvailability AllIncompatible =
        new(PlaytestingState.Incompatible, PlaytestingState.Incompatible, PlaytestingState.Incompatible)
        {
            RulesText = PlaytestingState.Incompatible
        };

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task AMigratedDatabaseBehindAVerifiedMarkerIsAvailable()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var availability = await guarded.GetRequiredService<IPlaytestingAvailabilityProbe>().ProbeAsync(Cancellation);

        Assert.Equal(AllAvailable, availability);
        Assert.Equal(PlaytestingState.Available, availability.RulesText);
        Assert.True(availability.RulesAvailable);
        Assert.True(availability.RulesTextAvailable);
        Assert.True(availability.BanlistWritable);
    }

    public static TheoryData<string, string?, string> ShapeRows() => new()
    {
        { RulesShape.ShapeName, null, nameof(PlaytestingState.Absent) },
        { RulesShape.ShapeName, "v0", nameof(PlaytestingState.Incompatible) },
        { RulesShape.ShapeName, "v2", nameof(PlaytestingState.Incompatible) },
        { RulesShape.ShapeName, "V1", nameof(PlaytestingState.Incompatible) },
        { RulesTextShape.ShapeName, null, nameof(PlaytestingState.Absent) },
        { RulesTextShape.ShapeName, "v0", nameof(PlaytestingState.Incompatible) },
        { RulesTextShape.ShapeName, "v2", nameof(PlaytestingState.Incompatible) },
        { "decks", null, nameof(PlaytestingState.Absent) },
        { "decks", "v2", nameof(PlaytestingState.Incompatible) },
        { CatalogShapeVersion.ShapeName, null, nameof(PlaytestingState.Absent) },
        { CatalogShapeVersion.ShapeName, "v0", nameof(PlaytestingState.Incompatible) }
    };

    /// <summary>
    /// A missing or other-version row changes only that shape's state without a restart, and
    /// restoring it makes everything available again. Only the <c>rules</c> row gates ruleset
    /// reads and writes; it and the <c>rules_text</c> row gate rule text; the <c>rules</c>,
    /// <c>decks</c>, and <c>catalog</c> rows gate banlist writes, and <c>rules_text</c> does not.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShapeRows))]
    public async Task EachRowGatesItsOwnState(string shape, string? version, string state)
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);
        var probe = guarded.GetRequiredService<IPlaytestingAvailabilityProbe>();
        Assert.Equal(AllAvailable, await probe.ProbeAsync(Cancellation));
        var expected = Enum.Parse<PlaytestingState>(state);

        await SetShapeRowAsync(fixture, shape, version, Cancellation);

        var observed = await probe.ProbeAsync(Cancellation);
        Assert.Equal(
            new PlaytestingAvailability(
                shape == RulesShape.ShapeName ? expected : PlaytestingState.Available,
                shape == "decks" ? expected : PlaytestingState.Available,
                shape == CatalogShapeVersion.ShapeName ? expected : PlaytestingState.Available)
            {
                RulesText = shape == RulesTextShape.ShapeName ? expected : PlaytestingState.Available
            },
            observed);
        Assert.Equal(shape != RulesShape.ShapeName, observed.RulesAvailable);
        Assert.Equal(shape is not RulesShape.ShapeName and not RulesTextShape.ShapeName, observed.RulesTextAvailable);
        Assert.Equal(shape == RulesTextShape.ShapeName, observed.BanlistWritable);

        await SetShapeRowAsync(fixture, shape, shape == CatalogShapeVersion.ShapeName ? CatalogShapeVersion.ManifestVersion : "v1", Cancellation);
        Assert.Equal(AllAvailable, await probe.ProbeAsync(Cancellation));
    }

    /// <summary>A provider whose one-shot guard has not verified the marker sees all four shapes as absent.</summary>
    [Fact]
    public async Task AnUnverifiedMarkerMakesEveryShapeAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await using var unguarded = CreateServices(fixture, RuntimeMode.PromoteAdmin);

        var availability = await unguarded.GetRequiredService<IPlaytestingAvailabilityProbe>().ProbeAsync(Cancellation);

        Assert.Equal(AllAbsent, availability);
        Assert.False(availability.RulesAvailable);
        Assert.False(availability.RulesTextAvailable);
        Assert.False(availability.BanlistWritable);
    }

    /// <summary>
    /// A database with the deck and catalog shapes but no ruleset or rule text table and no
    /// <c>rules</c> or <c>rules_text</c> row: ruleset and rule text reads are absent and banlist
    /// writes are refused.
    /// </summary>
    [Fact]
    public async Task ADatabaseWithoutTheRulesTablesIsRulesAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteMigratorAsync(
            "DROP TABLE public.mtg_rule_texts, public.mtg_rule_entries, public.mtg_rulesets;",
            Cancellation);
        await SetShapeRowAsync(fixture, RulesShape.ShapeName, null, Cancellation);
        await SetShapeRowAsync(fixture, RulesTextShape.ShapeName, null, Cancellation);
        await using var guarded = await CreateGuardedAsync(fixture, Cancellation);

        var availability = await guarded.GetRequiredService<IPlaytestingAvailabilityProbe>().ProbeAsync(Cancellation);

        Assert.Equal(
            new PlaytestingAvailability(PlaytestingState.Absent, PlaytestingState.Available, PlaytestingState.Available)
            {
                RulesText = PlaytestingState.Absent
            },
            availability);
        Assert.False(availability.BanlistWritable);
    }

    /// <summary>A database with no shape-version table yet is absent everywhere, not a probe failure.</summary>
    [Fact]
    public async Task AnUnmigratedDatabaseIsAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        var probe = new PlaytestingAvailabilityProbe(new PlatformContexts(fixture.WebConnectionString), new OpenGate());

        var availability = await probe.ProbeAsync(Cancellation);

        Assert.Equal(AllAbsent, availability);
    }

    /// <summary>A read that fails answers incompatible everywhere instead of throwing.</summary>
    [Fact]
    public async Task AFailedReadIsIncompatible()
    {
        var probe = new PlaytestingAvailabilityProbe(
            new PlatformContexts("Host=127.0.0.1;Port=1;Database=unreachable;Username=nobody;Timeout=1"),
            new OpenGate());

        var availability = await probe.ProbeAsync(Cancellation);

        Assert.Equal(AllIncompatible, availability);
    }

    /// <summary>
    /// A marker that names another server makes the one-shot guard refuse and leaves the gate
    /// closed, so the probe answers the rules text state absent with the others, never the
    /// record's default of available.
    /// </summary>
    [Fact]
    public async Task AMismatchedMarkerMakesTheRulesTextShapeAbsent()
    {
        await fixture.ResetAsync(Cancellation);
        await MigrateAsync(fixture, Cancellation);
        await fixture.ExecuteAdminAsync(
            "UPDATE grimoire_platform.database_marker SET server_identity = '1' || server_identity;",
            Cancellation);
        await using var services = CreateServices(fixture, RuntimeMode.PromoteAdmin);
        await Assert.ThrowsAsync<DatabaseRefusedException>(
            () => services.GetRequiredService<OneShotGuard>().RunAsync(Cancellation));

        var availability = await services.GetRequiredService<IPlaytestingAvailabilityProbe>().ProbeAsync(Cancellation);

        Assert.Equal(PlaytestingState.Absent, availability.RulesText);
        Assert.Equal(AllAbsent, availability);
        Assert.False(availability.RulesTextAvailable);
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
            () => guarded.GetRequiredService<IPlaytestingAvailabilityProbe>().ProbeAsync(cancelled.Token));
    }

    /// <summary>The wire tokens are the three fixed state names.</summary>
    [Fact]
    public void TheStateTokensAreFixed()
    {
        Assert.Equal(
            ["available", "absent", "incompatible"],
            new[] { PlaytestingState.Available, PlaytestingState.Absent, PlaytestingState.Incompatible }
                .Select(PlaytestingStateTokens.ToToken));
    }

    private sealed class PlatformContexts(string connectionString) : IDbContextFactory<PlatformDbContext>
    {
        public PlatformDbContext CreateDbContext()
        {
            var builder = new DbContextOptionsBuilder<PlatformDbContext>();
            builder.UseNpgsql(connectionString);
            return new PlatformDbContext(builder.Options);
        }
    }

    private sealed class OpenGate : IReadinessGate
    {
        public bool IsOpen => true;

        public Task WhenOpenAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
