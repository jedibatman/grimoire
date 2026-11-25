using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Decks.Internal.Construction;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Persistence;
using static Grimoire.Server.IntegrationTests.Decks.Construction.DeckCards;
using static Grimoire.Server.IntegrationTests.Playtesting.Readiness.PlaytestReadinessTestHost;

namespace Grimoire.Server.IntegrationTests.Playtesting.Readiness;

/// <summary>
/// The pre-action freshness check through the real Decks reader: one read per deck in seat
/// order and no catalog read; a deck whose rows changed, that was deleted, or that left the
/// Commander format is stale, listed once in identifier order; an unavailable Decks gate
/// answers unavailable.
/// </summary>
[Collection(PlaytestReadinessPostgreSqlTestGroup.Name)]
public sealed class PlaytestDeckFreshnessPostgreSqlTests(PostgreSqlFixture fixture)
{
    private static async Task<(PlaytestReadinessTestHost Host, Guid Owner, Guid Human, Guid[] Opponents, Features.Playtesting.Internal.Adapter.PlaytestTable Table)> StartedAsync(PostgreSqlFixture fixture)
    {
        var host = await CreateAsync(fixture);
        var owner = await host.NewUserAsync();
        var (human, opponents) = await host.ReadyTableAsync(owner);
        var prepared = await host.PreparedAsync(owner, human, opponents);
        Assert.True(prepared.Report.Ready);
        host.ResetCounts();
        host.Decks.Clock.Advance(TimeSpan.FromMinutes(1));
        return (host, owner, human, [.. opponents], prepared.Table);
    }

    [Fact]
    public async Task AnUnchangedTableIsFreshAfterFourDeckReads()
    {
        var (host, owner, human, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;

        Assert.IsType<PlaytestFreshness.Fresh>(await host.Freshness.CheckAsync(owner, table, Cancellation));

        Assert.Equal([human, .. opponents], host.Reader.Reads);
        Assert.Equal((0, 0, 0, 0, 0), (host.Reader.Lists, host.Cards.Reads, host.CatalogReadiness.Reads, host.Banlists.Reads, host.Rulesets.Reads));
    }

    [Fact]
    public async Task AChangedMainboardOrCommanderIsStale()
    {
        var (host, owner, human, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;

        await host.Decks.PutEntryAsync(owner, opponents[1], "mainboard", Island, 98);
        Assert.Equal([opponents[1]], Assert.IsType<PlaytestFreshness.Stale>(await host.Freshness.CheckAsync(owner, table, Cancellation)).StaleDeckIds);

        var commander = Assert.Single((await host.Decks.ConstructionAsync(owner, human)).Commanders);
        Assert.IsType<DeckConstructionOutcome.Succeeded>(
            await host.Decks.Construction.RemoveCommanderAsync(owner, human, commander.Id, Cancellation));
        var stale = Assert.IsType<PlaytestFreshness.Stale>(await host.Freshness.CheckAsync(owner, table, Cancellation));
        Assert.Equal([.. new[] { human, opponents[1] }.OrderBy(static id => id.ToString("D"), StringComparer.Ordinal)], stale.StaleDeckIds);
    }

    [Fact]
    public async Task ASideboardOrMaybeboardEditKeepsTheTableFresh()
    {
        var (host, owner, human, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;

        await host.Decks.PutEntryAsync(owner, human, "sideboard", SolRing, 1);
        await host.Decks.PutEntryAsync(owner, opponents[0], "maybeboard", Krenko, 1);
        await host.Decks.PutEntryAsync(owner, opponents[0], "sideboard", Mountain, 2);

        Assert.IsType<PlaytestFreshness.Fresh>(await host.Freshness.CheckAsync(owner, table, Cancellation));
    }

    [Fact]
    public async Task AMetadataEditMakesThatDeckStale()
    {
        var (host, owner, _, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;

        // A rename keeps the deck a Commander deck with the same rows; the fingerprint binds updated_at.
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Decks.Construction.UpdateMetadataAsync(
            owner, opponents[1], new DeckMetadataChange("Opponent Renamed", null, null), Cancellation));

        var stale = Assert.IsType<PlaytestFreshness.Stale>(await host.Freshness.CheckAsync(owner, table, Cancellation));

        Assert.Equal([opponents[1]], stale.StaleDeckIds);
    }

    [Fact]
    public async Task ADeletedOrNonCommanderDeckIsStale()
    {
        var (host, owner, _, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;

        Assert.IsType<DeckConstructionOutcome.Deleted>(await host.Decks.Construction.DeleteAsync(owner, opponents[0], Cancellation));
        Assert.IsType<DeckConstructionOutcome.Succeeded>(await host.Decks.Construction.UpdateMetadataAsync(
            owner, opponents[2], new DeckMetadataChange("Opponent Ready C", "modern", null), Cancellation));

        var stale = Assert.IsType<PlaytestFreshness.Stale>(await host.Freshness.CheckAsync(owner, table, Cancellation));

        Assert.Equal([.. new[] { opponents[0], opponents[2] }.OrderBy(static id => id.ToString("D"), StringComparer.Ordinal)], stale.StaleDeckIds);
        Assert.Equal(4, host.Reader.Reads.Count);
    }

    [Fact]
    public async Task AnotherOwnerSeesEveryDeckAsStale()
    {
        var (host, _, human, opponents, table) = await StartedAsync(fixture);
        await using var lease = host;
        var other = await host.NewUserAsync();

        var stale = Assert.IsType<PlaytestFreshness.Stale>(await host.Freshness.CheckAsync(other, table, Cancellation));

        Assert.Equal([.. opponents.Prepend(human).OrderBy(static id => id.ToString("D"), StringComparer.Ordinal)], stale.StaleDeckIds);
    }

    [Fact]
    public async Task AnUnavailableDecksGateAnswersUnavailableAtTheFirstRead()
    {
        var (host, owner, _, _, table) = await StartedAsync(fixture);
        await using var lease = host;
        host.Reader.Unavailable = DecksState.Absent;

        var freshness = await host.Freshness.CheckAsync(owner, table, Cancellation);

        Assert.Equal(DecksState.Absent, Assert.IsType<PlaytestFreshness.DecksUnavailable>(freshness).State);
        Assert.Single(host.Reader.Reads);
    }
}
