using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpConcurrencyTests;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The wire redaction rows of design Decision 17, and the old read-model assertions of
/// <c>decks_playtest_test.exs</c> carried to the wire: other seats' hidden zones are counts,
/// other seats' private log metadata is empty, no opponent hidden card name reaches any
/// response, and permuting the opponents' or <c>p1</c>'s hidden cards leaves the start and keep
/// responses identical apart from hash fields.
/// </summary>
public sealed class PlaytestHttpRedactionTests
{
    private static readonly string[] HashMembers = ["sessionId", "stateHash", "sessionFingerprint", "stateHashBefore", "stateHashAfter"];

    /// <summary>
    /// A walk through start, keep, the AI's keeps, several human actions, a read, and a conflict:
    /// at each checkpoint, every card name in another seat's hand or library that <c>p1</c>
    /// cannot see is absent from the response.
    /// </summary>
    [Fact]
    public async Task NoOpponentHiddenCardNameReachesAnyResponse()
    {
        using var host = PlaytestHttpTestHost.Create();
        host.Readiness.PinnedSeed = "redaction-walk-seed";
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var checkedNames = 0;

        void Check(string text)
        {
            var hidden = HiddenNames(host, sessionId);
            checkedNames += hidden.Count;
            foreach (var name in hidden)
            {
                Assert.DoesNotContain(JsonSerializer.Serialize(name), text, StringComparison.Ordinal);
                if (name.Length >= 8)
                {
                    Assert.DoesNotContain(name, text, StringComparison.Ordinal);
                }
            }
        }

        Assert.NotEmpty(HiddenNames(host, sessionId));
        Check(session.GetRawText());
        for (var step = 0; step < 8 && session.GetProperty("status").GetString() == "waiting"; step++)
        {
            using (var read = await ReadAsync(browser, sessionId))
            {
                Check(await read.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }

            using (var conflict = await ActAsync(browser, sessionId, "old-hash", "keep_hand"))
            {
                Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
                Check(await conflict.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
            }

            if (session.GetProperty("legalActions").GetArrayLength() == 0)
            {
                break;
            }

            using var response = await ActAsync(browser, sessionId, StateHash(session), SimpleAction(session));
            var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.OK, text);
            Check(text);
            session = JsonElement.Parse(text).GetProperty("session");
            if (session.GetProperty("stopReason").GetString() == PlaytestStopReasons.BudgetExhausted)
            {
                using var advanced = await AdvanceAsync(browser, sessionId, StateHash(session));
                var advancedText = await advanced.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
                Check(advancedText);
                session = JsonElement.Parse(advancedText).GetProperty("session");
            }
        }

        Assert.True(checkedNames > 0);
    }

    /// <summary>
    /// Two tables that differ only in the order of every opponent's library (so in which cards are
    /// in their hidden hands and libraries) answer the same responses, byte for byte once the
    /// handle and the hash fields are masked: the start, and the human's keep with the three AI
    /// keeps it triggers.
    /// </summary>
    /// <remarks>
    /// The comparison stops at the first human choice after the keeps. The policy keeps any
    /// opening hand, but from there the AI seats' decisions depend on their hidden hands, which
    /// the permutation changes, so later public states may rightly differ and a server-level
    /// permutation cannot hold. The rules library's redaction walk tests
    /// (<c>RedactionWalkTests</c> and <c>RedactionProperties</c> with <c>HiddenCardPermutation</c>
    /// in <c>Grimoire.GameRules.Tests</c>) cover later checkpoints at the projection level.
    /// </remarks>
    [Fact]
    public async Task PermutingOpponentsHiddenCardsLeavesResponsesIdenticalApartFromHashes()
    {
        using var host = PlaytestHttpTestHost.Create();
        host.Readiness.PinnedSeed = "permutation-seed";
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        var original = await StartAndKeepAsync(browser);
        foreach (var opponent in ScriptedPlaytestReadiness.Opponents)
        {
            var fixture = PlaytestGameFixtures.Decks.Single(deck => deck.Id == opponent);
            host.Readiness.Libraries[opponent] = [.. Enumerable.Reverse(fixture.Cards)];
        }

        var permuted = await StartAndKeepAsync(browser);

        Assert.NotEqual(OpponentHands(host, SessionId(original.Start)), OpponentHands(host, SessionId(permuted.Start)));
        Assert.Equal(Masked(original.Start), Masked(permuted.Start));
        Assert.Equal(PlaytestStopReasons.HumanChoice, permuted.Kept.GetProperty("stopReason").GetString());
        Assert.Equal(3, permuted.Kept.GetProperty("aiSteps").GetInt32());
        Assert.Equal(Masked(original.Kept), Masked(permuted.Kept));
    }

    /// <summary>
    /// Two tables that differ only in the order of <c>p1</c>'s own hidden library answer the same
    /// responses once the handle and hash fields are masked, at the start and after the keeps.
    /// A card's object identifier is its deck position, and the setup shuffle ranks positions, so
    /// the permutation keeps every position that lands in <c>p1</c>'s opening hand or within three
    /// cards of either end of its library and reverses the rest: the visible hand and the next
    /// draws stay the same while the hidden middle of the library changes.
    /// </summary>
    /// <remarks>
    /// As for the opponents, the comparison stops at the first human choice after the keeps; the
    /// rules library's redaction walk tests cover later checkpoints.
    /// </remarks>
    [Fact]
    public async Task PermutingTheHumansHiddenLibraryLeavesResponsesIdenticalApartFromHashes()
    {
        using var host = PlaytestHttpTestHost.Create();
        host.Readiness.PinnedSeed = "permutation-seed-p1";
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        var original = await StartAndKeepAsync(browser);
        var zones = host.State(SessionId(original.Start)).Game.Players["p1"].Zones;
        string[] cards = [.. PlaytestGameFixtures.Decks[0].Cards.SelectMany(static entry => Enumerable.Repeat(entry.Card, entry.Count))];
        var kept = new HashSet<int>(zones.Hand.Select(static card => Position(card.Id)));
        var library = zones.Library.Select(static card => Position(card.Id)).ToArray();
        Assert.True(library.Length > 12);
        kept.UnionWith(library.Take(3).Concat(library.TakeLast(3)));
        var moving = Enumerable.Range(0, cards.Length).Where(position => !kept.Contains(position)).ToArray();
        var reordered = (string[])cards.Clone();
        for (var index = 0; index < moving.Length; index++)
        {
            reordered[moving[index]] = cards[moving[^(index + 1)]];
        }

        host.Readiness.Libraries[ScriptedPlaytestReadiness.HumanDeck] = [.. reordered.Select(static card => new FixtureDeckEntry(card, 1))];
        var permuted = await StartAndKeepAsync(browser);

        Assert.NotEqual(LibraryNames(host, SessionId(original.Start)), LibraryNames(host, SessionId(permuted.Start)));
        Assert.Equal(Masked(original.Start), Masked(permuted.Start));
        Assert.Equal(Masked(original.Kept), Masked(permuted.Kept));
    }

    /// <summary>
    /// The old read-model assertions on the wire: <c>p1</c>'s hand is listed and every other
    /// seat's hand and library are counts; no game or projection object appears.
    /// </summary>
    [Fact]
    public async Task OtherSeatsHiddenZonesAreCounts()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);

        var session = await StartAsync(browser);

        Assert.Equal("waiting", session.GetProperty("status").GetString());
        var players = session.GetProperty("players").EnumerateArray().ToArray();
        Assert.Equal(["p1", "p2", "p3", "p4"], players.Select(static player => player.GetProperty("playerId").GetString()));
        Assert.Equal(["human", "ai", "ai", "ai"], players.Select(static player => player.GetProperty("controller").GetString()));
        Assert.Equal(ScriptedPlaytestReadiness.TableDecks, players.Select(static player => player.GetProperty("deckId").GetGuid()));
        var hand = players[0].GetProperty("hand");
        Assert.Equal(players[0].GetProperty("handCount").GetInt32(), hand.GetArrayLength());
        Assert.All(hand.EnumerateArray(), static card => Assert.False(string.IsNullOrEmpty(card.GetProperty("name").GetString())));
        foreach (var other in players[1..])
        {
            Assert.Equal(JsonValueKind.Null, other.GetProperty("hand").ValueKind);
            Assert.True(other.GetProperty("handCount").GetInt32() > 0);
            Assert.True(other.GetProperty("libraryCount").GetInt32() > 0);
        }

        Assert.Equal(["keep_hand", "mulligan"], ActionIds(session).Order(StringComparer.Ordinal));
        Assert.Empty(session.GetProperty("actionLog").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("stopReason").ValueKind);
    }

    /// <summary>
    /// After the human keeps and the AI seats keep, the log shows each entry's public metadata,
    /// <c>p1</c>'s own private metadata only, and never the engine input.
    /// </summary>
    [Fact]
    public async Task TheLogShowsOnlyTheHumansPrivateMetadata()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);

        var applied = await AppliedAsync(await ActAsync(browser, SessionId(start), StateHash(start), "keep_hand"));

        Assert.Equal(PlaytestStopReasons.HumanChoice, applied.GetProperty("stopReason").GetString());
        Assert.Equal(3, applied.GetProperty("aiSteps").GetInt32());
        var log = applied.GetProperty("session").GetProperty("actionLog").EnumerateArray().ToArray();
        Assert.Equal(["p1", "p2", "p3", "p4"], log.Select(static entry => entry.GetProperty("playerId").GetString()));
        var human = log[0];
        Assert.Equal(0, human.GetProperty("index").GetInt32());
        Assert.Equal("keep_hand", human.GetProperty("actionId").GetString());
        Assert.Equal("keep_hand", human.GetProperty("actionType").GetString());
        Assert.Equal(StateHash(start), human.GetProperty("stateHashBefore").GetString());
        Assert.NotEqual(human.GetProperty("stateHashBefore").GetString(), human.GetProperty("stateHashAfter").GetString());
        Assert.Equal("applied", human.GetProperty("public").GetProperty("result").GetString());
        foreach (var entry in log)
        {
            Assert.False(entry.TryGetProperty("engineInput", out _));
            if (entry.GetProperty("playerId").GetString() != "p1")
            {
                Assert.Equal(JsonValueKind.Object, entry.GetProperty("private").ValueKind);
                Assert.Empty(entry.GetProperty("private").EnumerateObject());
                Assert.Equal("ai", entry.GetProperty("public").GetProperty("actor").GetString());
            }
        }
    }

    /// <summary>
    /// The old input-metadata assertion on the wire: after two mulligans the human's only action is
    /// <c>bottom_hand</c>, whose required <c>object_ids</c> input the <c>objectIds</c> choice carries.
    /// </summary>
    [Fact]
    public async Task LegalActionInputsCarryTheirMetadataAndBrowserChoice()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);

        var first = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), "mulligan"));
        var session = await UntilHumanChoiceAsync(browser, first);
        var second = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), "mulligan"));

        var action = Assert.Single(second.GetProperty("session").GetProperty("legalActions").EnumerateArray());
        Assert.Equal("bottom_hand", action.GetProperty("id").GetString());
        var input = Assert.Single(action.GetProperty("inputs").EnumerateArray());
        Assert.Equal("object_ids", input.GetProperty("key").GetString());
        Assert.Equal("objectIds", input.GetProperty("choice").GetString());
        Assert.Equal("object_ids", input.GetProperty("kind").GetString());
        Assert.True(input.GetProperty("required").GetBoolean());
        Assert.Equal(1, input.GetProperty("min").GetInt32());
        Assert.Equal(1, input.GetProperty("max").GetInt32());
        Assert.Equal(JsonValueKind.Object, action.GetProperty("args").ValueKind);
        Assert.Equal(JsonValueKind.Array, action.GetProperty("costs").ValueKind);
    }

    /// <summary>
    /// The choice mapping of design Decision 6: each browser choice names one engine input, an
    /// engine name is not a choice, and a key the engine never publishes as an input has no choice.
    /// </summary>
    [Theory]
    [InlineData("targetObjectId", "target_object_id")]
    [InlineData("targetPlayerId", "target_player_id")]
    [InlineData("scryBottom", "scry_bottom")]
    [InlineData("payLife", "pay_life")]
    [InlineData("xValue", "x_value")]
    [InlineData("manaColor", "color")]
    [InlineData("revealCardId", "reveal_card_id")]
    [InlineData("libraryCardId", "library_card_id")]
    [InlineData("attackers", "attackers")]
    [InlineData("blockers", "blockers")]
    [InlineData("objectIds", "object_ids")]
    public void EachBrowserChoiceNamesOneEngineInput(string choice, string input)
    {
        Assert.Equal(input, PlaytestChoices.InputOf(choice));
        Assert.Equal(choice, PlaytestChoices.ChoiceOf(input));
        Assert.Null(PlaytestChoices.ChoiceOf("required_count"));
        Assert.Null(PlaytestChoices.InputOf("object_ids"));
        var mapped = PlaytestChoices.Map(JsonElement.Parse($"{{\"{choice}\":1,\"seat\":\"p2\"}}"));
        Assert.Contains(input, mapped.Entries.Keys);
        Assert.DoesNotContain("seat", mapped.Entries.Keys);
        Assert.Equal(2, mapped.Entries.Count);
    }

    /// <summary>
    /// A combat choice carries its rows as sent: a list of maps whose keys stay the engine's, so a
    /// published option's value round-trips to the engine unchanged.
    /// </summary>
    [Fact]
    public void ACombatChoiceCarriesItsRowsAsTheEnginePublishesThem()
    {
        var mapped = PlaytestChoices.Map(JsonElement.Parse(
            "{\"attackers\":[{\"attacker_id\":\"p1:battlefield:3\",\"defending_player_id\":\"p2\"}],\"blockers\":[]}"));

        Assert.Equal(
            RulesValue.Map(
            [
                ("attackers", RulesValue.List([RulesValue.Map([("attacker_id", "p1:battlefield:3"), ("defending_player_id", "p2")])])),
                ("blockers", RulesValue.List([])),
            ]),
            mapped);
    }

    /// <summary>The names another seat holds in its hand or library that <c>p1</c> cannot see anywhere.</summary>
    private static HashSet<string> HiddenNames(PlaytestHttpTestHost host, string sessionId)
    {
        var state = host.State(sessionId);
        var game = state.Game;
        var visible = new HashSet<string>(StringComparer.Ordinal);
        var p1 = game.Players["p1"].Zones;
        foreach (var card in p1.Library.Concat(p1.Hand).Concat(p1.Graveyard).Concat(p1.Exile).Concat(p1.Command).Concat(p1.Battlefield))
        {
            visible.Add(card.Name ?? string.Empty);
        }

        var view = RulesEngine.View(game, Viewer.Seat("p1"));
        foreach (var player in view.Players.Values)
        {
            var zones = player.Zones;
            foreach (var card in (zones.Hand ?? []).Concat(zones.Graveyard).Concat(zones.Exile).Concat(zones.Command).Concat(zones.Battlefield.Select(static permanent => permanent.Card)))
            {
                visible.Add(card.Name ?? string.Empty);
            }
        }

        foreach (var item in view.Stack)
        {
            visible.Add(item.Card?.Name ?? string.Empty);
        }

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, player) in game.Players)
        {
            if (id == "p1")
            {
                continue;
            }

            foreach (var card in player.Zones.Hand.Concat(player.Zones.Library))
            {
                if (card.Name is { Length: > 0 } name && !visible.Contains(name))
                {
                    hidden.Add(name);
                }
            }
        }

        return hidden;
    }

    /// <summary>A started session and the answer to its human keep.</summary>
    private static async Task<(JsonElement Start, JsonElement Kept)> StartAndKeepAsync(AccountBrowser browser)
    {
        var start = await StartAsync(browser);
        var kept = await AppliedAsync(await ActAsync(browser, SessionId(start), StateHash(start), "keep_hand"));
        return (start, kept);
    }

    /// <summary>The deck position of an object identifier such as <c>p1:library:12</c>.</summary>
    private static int Position(string objectId)
    {
        var parts = objectId.Split(':');
        Assert.Equal(3, parts.Length);
        Assert.Equal("library", parts[1]);
        return int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string LibraryNames(PlaytestHttpTestHost host, string sessionId) =>
        string.Join('|', host.State(sessionId).Game.Players["p1"].Zones.Library.Select(static card => card.CardId));

    private static string OpponentHands(PlaytestHttpTestHost host, string sessionId) =>
        string.Join('|', host.State(sessionId).Game.Players
            .Where(static player => player.Key != "p1")
            .Select(static player => string.Join(',', player.Value.Zones.Hand.Select(static card => card.CardId))));

    /// <summary>The response with the handle and every hash member replaced by a placeholder.</summary>
    private static string Masked(JsonElement response)
    {
        var node = JsonNode.Parse(response.GetRawText())!;
        Mask(node);
        return node.ToJsonString();
    }

    private static void Mask(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject members:
                foreach (var name in members.Select(static member => member.Key).ToArray())
                {
                    if (HashMembers.Contains(name))
                    {
                        members[name] = "masked";
                    }
                    else
                    {
                        Mask(members[name]);
                    }
                }

                break;
            case JsonArray items:
                foreach (var item in items)
                {
                    Mask(item);
                }

                break;
        }
    }
}
