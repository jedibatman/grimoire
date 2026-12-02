using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The setup, readiness, and start answers at the HTTP level, and the old start-gated-on-readiness
/// assertion: a blocked table answers <c>playtest-not-ready</c> with its readiness and holds no
/// session slot, and a start answers <c>201</c> without a <c>Location</c> header.
/// </summary>
public sealed class PlaytestHttpStartTests
{
    [Fact]
    public async Task SetupListsTheDeckAndTheOwnersOtherCommanderDecks()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var human = PlaytestGameFixtures.Decks[0];

        using var response = await SendAsync(browser, HttpMethod.Get, DeckPath(ScriptedPlaytestReadiness.HumanDeck));
        using var body = await OkAsync(response);

        var root = body.RootElement;
        Assert.Equal(["deck", "opponentCandidates", "supported"], root.EnumerateObject().Select(static member => member.Name).Order(StringComparer.Ordinal));
        var deck = root.GetProperty("deck");
        Assert.Equal(human.Id, deck.GetProperty("id").GetGuid());
        Assert.Equal(human.Name, deck.GetProperty("name").GetString());
        Assert.Equal("commander", deck.GetProperty("format").GetString());
        Assert.Equal(PlaytestHttpTestHost.Start, deck.GetProperty("insertedAt").GetDateTimeOffset());
        Assert.Equal(PlaytestHttpTestHost.Start, deck.GetProperty("updatedAt").GetDateTimeOffset());
        Assert.True(root.GetProperty("supported").GetBoolean());

        // The other user's deck and the owner's non-Commander deck are never candidates.
        var candidates = root.GetProperty("opponentCandidates").EnumerateArray().ToArray();
        Assert.Equal(
            PlaytestGameFixtures.Decks.Skip(1).Take(3).Select(static fixture => fixture.Name).Order(StringComparer.Ordinal),
            candidates.Select(static candidate => candidate.GetProperty("name").GetString()));
        Assert.Equal(
            ScriptedPlaytestReadiness.Opponents.Order(),
            candidates.Select(static candidate => candidate.GetProperty("id").GetGuid()).Order());
        Assert.All(candidates, static candidate => Assert.Equal("commander", candidate.GetProperty("format").GetString()));

        using var other = await SendAsync(browser, HttpMethod.Get, DeckPath(PlaytestHttpTestHost.NonCommanderDeckId));
        using var otherBody = await OkAsync(other);
        Assert.False(otherBody.RootElement.GetProperty("supported").GetBoolean());
        Assert.Equal("standard", otherBody.RootElement.GetProperty("deck").GetProperty("format").GetString());
        Assert.Equal(4, otherBody.RootElement.GetProperty("opponentCandidates").GetArrayLength());
    }

    [Fact]
    public async Task ReadinessAnswersTheGroupedReportAndReservesNothing()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), TableBody());
        using var body = await OkAsync(response);

        var root = body.RootElement;
        Assert.True(root.GetProperty("ready").GetBoolean());
        Assert.Empty(root.GetProperty("blockers").EnumerateArray());
        var decks = root.GetProperty("decks").EnumerateArray().ToArray();
        Assert.Equal(ScriptedPlaytestReadiness.TableDecks, decks.Select(static deck => deck.GetProperty("deckId").GetGuid()));
        Assert.Equal(["p1", "p2", "p3", "p4"], decks.Select(static deck => deck.GetProperty("playerId").GetString()));
        Assert.Equal(["human", "ai", "ai", "ai"], decks.Select(static deck => deck.GetProperty("controller").GetString()));
        Assert.Equal(PlaytestGameFixtures.Decks.Take(4).Select(static deck => deck.Name), decks.Select(static deck => deck.GetProperty("deckName").GetString()));
        Assert.All(decks, static deck =>
        {
            Assert.True(deck.GetProperty("ready").GetBoolean());
            Assert.Equal("commander", deck.GetProperty("format").GetString());
            Assert.Equal("valid", deck.GetProperty("validationStatus").GetString());
            Assert.Empty(deck.GetProperty("blockers").EnumerateArray());
        });

        var facts = root.GetProperty("facts");
        Assert.False(string.IsNullOrEmpty(facts.GetProperty("sessionFingerprint").GetString()));
        Assert.False(string.IsNullOrEmpty(facts.GetProperty("snapshotDigest").GetString()));
        Assert.Equal("completed", facts.GetProperty("rulesetStatus").GetString());
        Assert.Equal("fixture-rules-v1", facts.GetProperty("rulesetVersion").GetString());
        Assert.Equal(JsonValueKind.Null, facts.GetProperty("banlistSnapshotId").ValueKind);
        Assert.Equal(0, facts.GetProperty("banlistUnresolvedEntryCount").GetInt32());
        Assert.True(facts.GetProperty("catalogReady").GetBoolean());
        Assert.Equal(PlaytestGameFixtures.Bundle.Capabilities!.Version, facts.GetProperty("capabilityBundleVersion").GetString());
        Assert.Matches("^capabilities-[0-9a-f]{64}$", facts.GetProperty("capabilityBundleVersion").GetString());
        Assert.Equal(0, facts.GetProperty("unsupportedCardCount").GetInt32());

        Assert.Equal(0, host.Store.LiveCount);
        Assert.Equal(1, host.Readiness.Prepares);
    }

    /// <summary>A blocked readiness preview is still a <c>200</c>: the report says why.</summary>
    [Fact]
    public async Task ABlockedReadinessPreviewIsAReportNotAProblem()
    {
        using var host = PlaytestHttpTestHost.Create();
        host.Readiness.Blocked = true;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), TableBody());
        using var body = await OkAsync(response);

        Assert.False(body.RootElement.GetProperty("ready").GetBoolean());
        AssertTheTableBlocker(body.RootElement);
    }

    /// <summary>
    /// The old start-gated-on-readiness assertion on the wire: a blocked table answers
    /// <c>playtest-not-ready</c> with the readiness report, and no attempt holds a session slot,
    /// so a later start under the per-user cap still succeeds.
    /// </summary>
    [Fact]
    public async Task ABlockedStartAnswersNotReadyAndHoldsNoSlot()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        await StartAsync(browser);
        await StartAsync(browser);
        var live = host.Store.LiveCount;
        host.Readiness.Blocked = true;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), TableBody());
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.NotReady);
            var readiness = problem.RootElement.GetProperty(PlaytestProblemTypes.ReadinessMember);
            Assert.False(readiness.GetProperty("ready").GetBoolean());
            AssertTheTableBlocker(readiness);
            Assert.Equal(4, readiness.GetProperty("decks").GetArrayLength());
            Assert.False(problem.RootElement.TryGetProperty("sessionId", out _));
            Assert.Equal(live, host.Store.LiveCount);
        }

        host.Readiness.Blocked = false;
        await StartAsync(browser);
        Assert.Equal(live + 1, host.Store.LiveCount);
    }

    /// <summary>A start answers <c>201</c> with the read model and no <c>Location</c>, so the handle never reaches a URL.</summary>
    [Fact]
    public async Task AStartAnswersCreatedWithoutALocation()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        using var response = await SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), TableBody());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain(response.Headers, static header => header.Key.Equals("Location", StringComparison.OrdinalIgnoreCase));
        using var body = await OkAsync(response, HttpStatusCode.Created);
        var sessionId = SessionId(body.RootElement);
        Assert.Equal(StateHash(body.RootElement), host.State(sessionId).StateHash);
        Assert.Equal(1, host.Store.LiveCount);
    }

    private static void AssertTheTableBlocker(JsonElement readiness)
    {
        var blocker = Assert.Single(readiness.GetProperty("blockers").EnumerateArray());
        Assert.Equal(PlaytestBlockerScopes.Table, blocker.GetProperty("scope").GetString());
        Assert.Equal("ruleset_missing", blocker.GetProperty("code").GetString());
        Assert.Equal("Load a ruleset.", blocker.GetProperty("message").GetString());
        Assert.Equal(1, blocker.GetProperty("count").GetInt32());
        Assert.Equal(JsonValueKind.Null, blocker.GetProperty("deckId").ValueKind);
        Assert.Equal(JsonValueKind.Object, blocker.GetProperty("details").ValueKind);
    }
}
