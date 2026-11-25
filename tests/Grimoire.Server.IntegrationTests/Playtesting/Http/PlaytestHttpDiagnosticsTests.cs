using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Microsoft.Extensions.Logging;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpConcurrencyTests;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The diagnostics row of design Decision 17 for the transport: each command event (2120 to
/// 2125) and each readiness event (2150 to 2152) fires with its fields on the transport's
/// routes, and a sentinel scan of everything the application categories logged finds no
/// session handle, deck identifier, seed (pinned or generated), state hash, session
/// fingerprint, action identifier, card name, or deck name.
/// </summary>
public sealed class PlaytestHttpDiagnosticsTests
{
    private const string Seed = "zq7seed-diagnostics";

    [Fact]
    public async Task EveryTransportEventFiresWithItsFieldsAndNoForbiddenValue()
    {
        using var logs = new TestLogCollectorProvider();
        using var host = PlaytestHttpTestHost.Create(logs, LogLevel.Trace);
        host.Readiness.PinnedSeed = Seed;
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var sessionIds = new List<string>();
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        var actionIds = new HashSet<string>(StringComparer.Ordinal);

        void Remember(JsonElement session)
        {
            sessionIds.Add(SessionId(session));
            hashes.Add(StateHash(session));
            hashes.Add(session.GetProperty("sessionFingerprint").GetString()!);
            foreach (var id in ActionIds(session))
            {
                actionIds.Add(id);
            }

            foreach (var entry in session.GetProperty("actionLog").EnumerateArray())
            {
                actionIds.Add(entry.GetProperty("actionId").GetString()!);
                hashes.Add(entry.GetProperty("stateHashBefore").GetString()!);
                hashes.Add(entry.GetProperty("stateHashAfter").GetString()!);
            }
        }

        async Task ExpectAsync(HttpStatusCode status, Task<HttpResponseMessage> sending)
        {
            using var response = await sending;
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == status, $"Expected {(int)status}, got {(int)response.StatusCode}: {text}");
        }

        // Setup, readiness (2150 ready), a refused request (2151), and unknown and malformed route decks (2151 deck_not_found).
        await ExpectAsync(HttpStatusCode.OK, SendAsync(browser, HttpMethod.Get, DeckPath(ScriptedPlaytestReadiness.HumanDeck)));
        await ExpectAsync(HttpStatusCode.OK, SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), TableBody()));
        await ExpectAsync(
            HttpStatusCode.BadRequest,
            SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), TableBody(ScriptedPlaytestReadiness.Opponents[0].ToString("D"))));
        await ExpectAsync(HttpStatusCode.NotFound, SendAsync(browser, HttpMethod.Post, DeckPath(Guid.NewGuid(), "/sessions"), TableBody()));

        // A malformed route deck logs the same 2151 deck_not_found as an unknown one, without reaching readiness.
        var prepares = host.Readiness.Prepares;
        await ExpectAsync(HttpStatusCode.NotFound, SendAsync(browser, HttpMethod.Post, $"{Prefix}/decks/not-a-deck/readiness", TableBody()));
        Assert.Equal(prepares, host.Readiness.Prepares);

        // A blocked start (2150 blocked), then a start (2150 ready, 2100).
        host.Readiness.Blocked = true;
        await ExpectAsync((HttpStatusCode)422, SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), TableBody()));
        host.Readiness.Blocked = false;
        var start = await StartAsync(browser);
        Remember(start);
        var sessionId = SessionId(start);

        // Rejected (2121), applied (2120), replayed (2125), reused (2124), conflict (2122 state_hash), nothing to advance (2121).
        await ExpectAsync((HttpStatusCode)422, ActAsync(browser, sessionId, StateHash(start), "forged_action"));
        var commandId = Guid.NewGuid();
        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), "keep_hand", commandId));
        Remember(applied.GetProperty("session"));
        await ExpectAsync(HttpStatusCode.OK, ActAsync(browser, sessionId, StateHash(start), "keep_hand", commandId));
        await ExpectAsync(HttpStatusCode.Conflict, ActAsync(browser, sessionId, StateHash(start), "mulligan", commandId));
        await ExpectAsync(HttpStatusCode.Conflict, ActAsync(browser, sessionId, StateHash(start), "keep_hand"));
        var current = applied.GetProperty("session");
        await ExpectAsync((HttpStatusCode)422, AdvanceAsync(browser, sessionId, StateHash(current)));

        // A gate timeout (2122 gate_timeout).
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Freshness.Hold = hold;
        var entered = host.Freshness.Entered.Task;
        var held = ActAsync(browser, sessionId, StateHash(current), SimpleAction(current));
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        var timers = host.StoreClock.Timers;
        var waiting = ActAsync(browser, sessionId, StateHash(current), SimpleAction(current));
        await host.StoreClock.WhenTimers(timers + 1).WaitAsync(TestContext.Current.CancellationToken);
        host.Clock.Advance(TimeSpan.FromSeconds(10));
        await ExpectAsync(HttpStatusCode.Conflict, waiting);
        hold.SetResult();
        var second = await AppliedAsync(await held);
        Remember(second.GetProperty("session"));

        // Unavailable decks on an action (2152 decks), then stale (2123).
        host.Freshness.Answer = static () => new PlaytestFreshness.DecksUnavailable(DecksState.Incompatible);
        var next = await UntilHumanChoiceAsync(browser, second);
        Remember(next);
        await ExpectAsync(HttpStatusCode.ServiceUnavailable, ActAsync(browser, sessionId, StateHash(next), SimpleAction(next)));
        host.Freshness.Answer = static () => new PlaytestFreshness.Stale([.. ScriptedPlaytestReadiness.TableDecks.Order()]);
        await ExpectAsync(HttpStatusCode.Conflict, ActAsync(browser, sessionId, StateHash(next), SimpleAction(next)));

        // Catalog unavailable on readiness, and the rules shape on read and delete (2152).
        host.Readiness.PreparationOverride = new PlaytestPreparation.CatalogUnavailable(CatalogState.Incompatible);
        await ExpectAsync(HttpStatusCode.ServiceUnavailable, SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/readiness"), TableBody()));
        host.Readiness.PreparationOverride = null;
        host.Availability.Rules = PlaytestingState.Absent;
        await ExpectAsync(HttpStatusCode.ServiceUnavailable, ReadAsync(browser, sessionId));
        await ExpectAsync(HttpStatusCode.ServiceUnavailable, DeleteAsync(browser, sessionId));

        var entries = logs.Entries;
        IReadOnlyList<CapturedLogEntry> Events(int id) => [.. entries.Where(entry => entry.EventId.Id == id)];
        static object? Field(CapturedLogEntry entry, string name) => entry.Properties.GetValueOrDefault(name);

        Assert.Contains(Events(2120), entry =>
            Field(entry, "route") as string == "playtest_action" &&
            Field(entry, "stopReason") as string == "human_choice" &&
            Equals(Field(entry, "aiSteps"), 3) &&
            Field(entry, "fingerprint") as string == start.GetProperty("sessionFingerprint").GetString()![..12]);
        Assert.True(Events(2120).Count >= 2);
        Assert.Contains(Events(2121), entry => Field(entry, "route") as string == "playtest_action" && Field(entry, "reason") as string == "illegal_action_id");
        Assert.Contains(Events(2121), entry => Field(entry, "route") as string == "playtest_advance" && Field(entry, "reason") as string == "nothing_to_advance");
        Assert.Contains(Events(2122), entry => Field(entry, "cause") as string == "state_hash");
        Assert.Contains(Events(2122), entry => Field(entry, "cause") as string == "gate_timeout");
        Assert.Equal(4, Field(Assert.Single(Events(2123)), "staleDeckCount"));
        Assert.Equal("playtest_action", Field(Assert.Single(Events(2124)), "route"));
        Assert.Equal("playtest_action", Field(Assert.Single(Events(2125)), "route"));
        Assert.NotEmpty(Events(2126));
        Assert.Contains(Events(2100), entry => Field(entry, "route") as string == "playtest_start");
        Assert.Contains(Events(2101), entry => Field(entry, "reason") as string == "stale");

        Assert.Contains(Events(2150), entry => Field(entry, "route") as string == "playtest_readiness" && Field(entry, "outcome") as string == "ready");
        Assert.Contains(Events(2150), entry => Field(entry, "route") as string == "playtest_start" && Field(entry, "outcome") as string == "ready");
        Assert.Contains(Events(2150), entry => Field(entry, "route") as string == "playtest_start" && Field(entry, "outcome") as string == "blocked");
        Assert.Contains(Events(2151), entry => Field(entry, "route") as string == "playtest_readiness" && Field(entry, "reason") as string == PlaytestRequestRejections.OpponentCount);
        Assert.Contains(Events(2151), entry => Field(entry, "route") as string == "playtest_start" && Field(entry, "reason") as string == "deck_not_found");
        Assert.Contains(Events(2151), entry => Field(entry, "route") as string == "playtest_readiness" && Field(entry, "reason") as string == "deck_not_found");
        Assert.Contains(Events(2152), entry => Field(entry, "route") as string == "playtest_action" && Field(entry, "dependency") as string == "decks" && Field(entry, "state") as string == "incompatible");
        Assert.Contains(Events(2152), entry => Field(entry, "route") as string == "playtest_readiness" && Field(entry, "dependency") as string == "catalog" && Field(entry, "state") as string == "incompatible");
        Assert.Contains(Events(2152), entry => Field(entry, "route") as string == "playtest_read" && Field(entry, "dependency") as string == "rules" && Field(entry, "state") as string == "absent");
        Assert.Contains(Events(2152), entry => Field(entry, "route") as string == "playtest_delete" && Field(entry, "dependency") as string == "rules");

        // The sentinel scan over every application entry.
        var forbidden = new List<string> { Seed };
        Assert.NotEmpty(host.Readiness.Seeds);
        forbidden.AddRange(host.Readiness.Seeds);
        forbidden.AddRange(sessionIds);
        forbidden.AddRange(hashes);
        forbidden.AddRange(actionIds.Where(static id => id.Contains(':', StringComparison.Ordinal) || id.Length >= 10));
        forbidden.AddRange(ScriptedPlaytestReadiness.TableDecks.SelectMany(static id => new[] { id.ToString("D"), id.ToString("N") }));
        forbidden.AddRange(PlaytestGameFixtures.Cards.Select(static card => card.Name).Where(static name => name.Length >= 8));
        forbidden.AddRange(PlaytestGameFixtures.Decks.Select(static deck => deck.Name));
        var application = entries.Where(static entry => entry.Category.StartsWith("Grimoire", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(application);
        foreach (var entry in application)
        {
            foreach (var value in forbidden)
            {
                Assert.False(
                    entry.SearchableText.Contains(value, StringComparison.Ordinal),
                    $"Event {entry.EventId.Id} ({entry.Category}) carries a forbidden value.");
            }
        }
    }
}
