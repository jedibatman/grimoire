using System.Collections.Immutable;
using System.Net;
using System.Text.Json;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Microsoft.Extensions.DependencyInjection;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttpConcurrencyTests;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// Command answers past the happy path: the old "rejects forged playtest actions that need
/// browser input" assertion carried to the wire, a choice outside its published options, and an
/// AI failure that keeps the human's action and the steps before it.
/// </summary>
public sealed class PlaytestHttpCommandTests
{
    /// <summary>The seed of the session-port land-play scenario, so the HTTP walk reaches the same table.</summary>
    private const string LandPlaySeed = "session-seed";

    /// <summary>The seed of the policy reveal-land scenario, whose first Snarl play has a land to reveal.</summary>
    private const string RevealSeed = "policy-seed";

    /// <summary>The human's commander in the walk fixtures' first deck: a {G} 2/2.</summary>
    private const string HumanCommander = "Simic Envoy";

    private static readonly string[] PassiveOrder = ["keep_hand", "draw", "declare_attackers", "declare_blockers", "assign_combat_damage", "pass_priority"];

    /// <summary>
    /// The old <c>deck_live_test.exs</c> test "rejects forged playtest actions that need browser
    /// input", now with the browser input: after two mulligans the human's only action is
    /// <c>bottom_hand</c>, whose <c>object_ids</c> input the <c>objectIds</c> choice carries.
    /// Posting it without choices, with no cards, or under a choice the browser does not have is
    /// rejected with the engine's reason, and the state hash and the log stay as they were; the
    /// owed hand card then goes to the bottom.
    /// </summary>
    [Fact]
    public async Task ABottomHandTakesExactlyThePublishedHandCards()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var first = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), "mulligan"));
        var session = await UntilHumanChoiceAsync(browser, first);
        var second = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), "mulligan"));
        var current = second.GetProperty("session");
        Assert.Equal(["bottom_hand"], ActionIds(current));
        var hand = current.GetProperty("players")[0].GetProperty("hand")[0].GetProperty("id").GetString()!;
        var logLength = current.GetProperty("actionLog").GetArrayLength();

        (object? Choices, string Reason)[] cases =
        [
            (null, RulesErrorCodes.InvalidBottomCount),
            (new { }, RulesErrorCodes.InvalidBottomCount),
            (new { objectIds = Array.Empty<string>() }, RulesErrorCodes.InvalidBottomCount),
            (new { cards = new[] { hand } }, RulesErrorCodes.UnexpectedActionArgs),
        ];
        foreach (var (choices, reason) in cases)
        {
            using var response = await ActAsync(browser, sessionId, StateHash(current), "bottom_hand", choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(reason, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        using var read = await ReadAsync(browser, sessionId);
        using var after = await OkAsync(read);
        Assert.Equal(StateHash(current), StateHash(after.RootElement));
        Assert.Equal(logLength, after.RootElement.GetProperty("actionLog").GetArrayLength());
        Assert.Equal(["bottom_hand"], ActionIds(after.RootElement));
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        var bottomed = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(current), "bottom_hand", choices: new { objectIds = new[] { hand } }));
        Assert.Equal(RulesValue.Map([("object_ids", RulesValue.List([hand]))]), host.State(sessionId).ActionLog[logLength].EngineInput);
        Assert.DoesNotContain(
            bottomed.GetProperty("session").GetProperty("players")[0].GetProperty("hand").EnumerateArray(),
            card => card.GetProperty("id").GetString() == hand);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A choice outside its published options: the human's first land play of a Breeding Pool
    /// publishes a <c>pay_life</c> input, and <c>payLife: "yes"</c> is rejected with the engine's
    /// reason without changing the state, while <c>payLife: true</c> applies. The table is the
    /// session port's land-play scenario, reached by a passive human over HTTP.
    /// </summary>
    [Fact]
    public async Task AChoiceOutsideItsPublishedOptionsIsRejected()
    {
        using var host = PlaytestHttpTestHost.Create();
        host.Readiness.PinnedSeed = LandPlaySeed;
        host.Readiness.Libraries[ScriptedPlaytestReadiness.HumanDeck] = [new("breeding-pool", 20), new("island", 20)];
        string[] opponentCards = ["archive-courier", "skyline-gull", "ember-imp"];
        for (var index = 0; index < opponentCards.Length; index++)
        {
            host.Readiness.Libraries[ScriptedPlaytestReadiness.Opponents[index]] = [new(opponentCards[index], 40)];
        }

        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var play = await UntilHumanActionAsync(browser, session, "play_land", "Breeding Pool");
        session = play.Session;
        var input = Assert.Single(play.Action.GetProperty("inputs").EnumerateArray(), static input => input.GetProperty("key").GetString() == "pay_life");
        Assert.Equal(PlaytestRequestFields.PayLife, input.GetProperty("choice").GetString());
        var actionId = play.Action.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();

        using (var response = await ActAsync(browser, sessionId, StateHash(session), actionId, choices: new { payLife = "yes" }))
        {
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal("invalid_pay_life_choice", problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), actionId, choices: new { payLife = true }));
        var entry = applied.GetProperty("session").GetProperty("actionLog")[logLength];
        Assert.Equal(actionId, entry.GetProperty("actionId").GetString());
        Assert.Equal("p1", entry.GetProperty("playerId").GetString());
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A mana ability that asks for a color: after the human plays Command Tower, tapping it
    /// publishes a required <c>color</c> input carried by <c>manaColor</c>, whose options are the
    /// commander's colors. <c>manaColor</c> on an action that does not declare it, a color outside
    /// the options, and no color at all are each rejected with their reason and change nothing; a
    /// published color applies.
    /// </summary>
    [Fact]
    public async Task AManaColorChoiceAppliesOnlyWithAPublishedColor()
    {
        using var host = LandPlayHost(LandPlaySeed, "command-tower", "forest");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var play = await UntilHumanActionAsync(browser, session, "play_land", "Command Tower");
        session = play.Session;
        var playId = play.Action.GetProperty("id").GetString()!;

        using (var response = await ActAsync(browser, sessionId, StateHash(session), playId, choices: new { manaColor = "green" }))
        {
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(RulesErrorCodes.UnexpectedActionArgs, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), playId)));
        var tap = Assert.Single(session.GetProperty("legalActions").EnumerateArray(), static action =>
            action.GetProperty("type").GetString() == "activate_mana_ability" && action.GetProperty("objectName").GetString() == "Command Tower");
        var input = Assert.Single(tap.GetProperty("inputs").EnumerateArray());
        Assert.Equal("color", input.GetProperty("key").GetString());
        Assert.Equal(PlaytestRequestFields.ManaColor, input.GetProperty("choice").GetString());
        Assert.Equal("mana_color", input.GetProperty("kind").GetString());
        Assert.True(input.GetProperty("required").GetBoolean());
        Assert.Equal(["blue", "green"], input.GetProperty("options").EnumerateArray().Select(static option => option.GetProperty("value").GetString()).Order(StringComparer.Ordinal));
        var tapId = tap.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();

        (object? Choices, string Reason)[] cases =
        [
            (null, RulesErrorCodes.ManaColorChoiceRequired),
            (new { manaColor = "white" }, RulesErrorCodes.InvalidManaColor),
        ];
        foreach (var (choices, reason) in cases)
        {
            using var response = await ActAsync(browser, sessionId, StateHash(session), tapId, choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(reason, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), tapId, choices: new { manaColor = "green" }));
        Assert.Equal(tapId, applied.GetProperty("session").GetProperty("actionLog")[logLength].GetProperty("actionId").GetString());
        Assert.Equal(RulesValue.Map([("color", "green")]), host.State(sessionId).ActionLog[logLength].EngineInput);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A land that may reveal a card: Vineglimmer Snarl's land play publishes an optional
    /// <c>reveal_card_id</c> input carried by <c>revealCardId</c>, whose options are the Forests
    /// and Islands in hand. A card outside the options is rejected with the engine's reason and
    /// changes nothing; a published card applies and the Snarl enters untapped.
    /// </summary>
    [Fact]
    public async Task ARevealChoiceAppliesOnlyWithAPublishedCard()
    {
        using var host = LandPlayHost(RevealSeed, "vineglimmer-snarl", "forest");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var play = await UntilHumanActionAsync(browser, session, "play_land", "Vineglimmer Snarl");
        session = play.Session;
        var input = Assert.Single(play.Action.GetProperty("inputs").EnumerateArray());
        Assert.Equal("reveal_card_id", input.GetProperty("key").GetString());
        Assert.Equal(PlaytestRequestFields.RevealCardId, input.GetProperty("choice").GetString());
        Assert.False(input.GetProperty("required").GetBoolean());
        var options = input.GetProperty("options").EnumerateArray().Select(static option => option.GetProperty("value").GetString()!).ToArray();
        Assert.NotEmpty(options);
        var actionId = play.Action.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();

        using (var response = await ActAsync(browser, sessionId, StateHash(session), actionId, choices: new { revealCardId = "p1:hand:99" }))
        {
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(RulesErrorCodes.InvalidRevealCardChoice, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), actionId, choices: new { revealCardId = options[0] }));
        Assert.Equal(actionId, applied.GetProperty("session").GetProperty("actionLog")[logLength].GetProperty("actionId").GetString());
        Assert.Equal(RulesValue.Map([("reveal_card_id", options[0])]), host.State(sessionId).ActionLog[logLength].EngineInput);
        Assert.False(PlaytestDriver.Battlefield(host.Session, host.State(sessionId), "Vineglimmer Snarl").Tapped);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// Not revealing: the same Snarl play with no choices, or with an explicit
    /// <c>revealCardId: null</c>, applies with no engine input and the Snarl enters tapped.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARevealLeftOutPlaysTheSnarlTapped(bool explicitNull)
    {
        using var host = LandPlayHost(RevealSeed, "vineglimmer-snarl", "forest");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var play = await UntilHumanActionAsync(browser, session, "play_land", "Vineglimmer Snarl");
        session = play.Session;
        Assert.NotEmpty(Assert.Single(play.Action.GetProperty("inputs").EnumerateArray()).GetProperty("options").EnumerateArray());
        var actionId = play.Action.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();

        var choices = explicitNull ? new { revealCardId = (string?)null } : null;
        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), actionId, choices: choices));

        Assert.Equal(actionId, applied.GetProperty("session").GetProperty("actionLog")[logLength].GetProperty("actionId").GetString());
        Assert.Empty(host.State(sessionId).ActionLog[logLength].EngineInput.Entries);
        Assert.True(PlaytestDriver.Battlefield(host.Session, host.State(sessionId), "Vineglimmer Snarl").Tapped);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A fetch land's search: after the human plays Terramorphic Expanse, its ability publishes an
    /// optional <c>library_card_id</c> input carried by <c>libraryCardId</c>, whose options are the
    /// basic lands in the library. <c>libraryCardId</c> on an action that does not declare it and a
    /// card outside the options are each rejected with their reason and change nothing; a
    /// published card applies, and once the ability resolves that Forest is on the battlefield.
    /// </summary>
    [Fact]
    public async Task ALibrarySearchFindsOnlyAPublishedCard()
    {
        using var host = LandPlayHost(RevealSeed, "terramorphic-expanse", "forest");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var play = await UntilHumanActionAsync(browser, session, "play_land", "Terramorphic Expanse");
        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(browser, sessionId, StateHash(play.Session), play.Action.GetProperty("id").GetString()!)));
        var search = Assert.Single(session.GetProperty("legalActions").EnumerateArray(), static action =>
            action.GetProperty("type").GetString() == "activate_ability" && action.GetProperty("objectName").GetString() == "Terramorphic Expanse");
        var input = Assert.Single(search.GetProperty("inputs").EnumerateArray());
        Assert.Equal("library_card_id", input.GetProperty("key").GetString());
        Assert.Equal(PlaytestRequestFields.LibraryCardId, input.GetProperty("choice").GetString());
        Assert.Equal("library_card", input.GetProperty("kind").GetString());
        Assert.False(input.GetProperty("required").GetBoolean());
        var options = input.GetProperty("options").EnumerateArray().ToArray();
        Assert.NotEmpty(options);
        Assert.All(options, static option => Assert.Equal("Forest", option.GetProperty("label").GetString()));
        var cardId = options[0].GetProperty("value").GetString()!;
        var searchId = search.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();

        (string ActionId, object Choices, string Reason)[] cases =
        [
            ("pass_priority", new { libraryCardId = cardId }, RulesErrorCodes.UnexpectedActionArgs),
            (searchId, new { libraryCardId = "p1:library:999" }, RulesErrorCodes.InvalidLibraryCardChoice),
        ];
        foreach (var (actionId, choices, reason) in cases)
        {
            using var response = await ActAsync(browser, sessionId, StateHash(session), actionId, choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(reason, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), searchId, choices: new { libraryCardId = cardId })));
        Assert.Equal(RulesValue.Map([("library_card_id", cardId)]), host.State(sessionId).ActionLog[logLength].EngineInput);
        for (var guard = 0; guard < 4 && session.GetProperty("table").GetProperty("stack").GetArrayLength() > 0; guard++)
        {
            session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), "pass_priority")));
        }

        Assert.Empty(session.GetProperty("table").GetProperty("stack").EnumerateArray());
        Assert.Equal(
            ["Forest"],
            Player(session, "p1").GetProperty("battlefield").EnumerateArray().Select(static permanent => permanent.GetProperty("card").GetProperty("name").GetString()));
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// An attack: the human, on a library of Forests, casts Simic Envoy from the command zone on
    /// its first turn, and on its next turn the attack declaration publishes an optional
    /// <c>attackers</c> input carried by <c>attackers</c>, one row per defending seat. A row
    /// outside the options, two rows for one creature, a value that is not a list, and
    /// <c>blockers</c> on this action are each rejected with their reason and change nothing; the
    /// published row to Seat 2 applies, and combat damage takes 2 life from Seat 2.
    /// </summary>
    [Fact]
    public async Task AnAttackDeclaresOnlyPublishedRowsAndDealsItsDamage()
    {
        using var host = LandPlayHost(LandPlaySeed, "forest", "forest");
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var declare = await UntilCommanderActionAsync(browser, session, "declare_attackers");
        session = declare.Session;
        var input = Assert.Single(declare.Action.GetProperty("inputs").EnumerateArray());
        Assert.Equal("attackers", input.GetProperty("key").GetString());
        Assert.Equal(PlaytestRequestFields.Attackers, input.GetProperty("choice").GetString());
        Assert.Equal("attackers", input.GetProperty("kind").GetString());
        Assert.False(input.GetProperty("required").GetBoolean());
        var options = input.GetProperty("options").EnumerateArray().ToArray();
        Assert.Equal(["p2", "p3", "p4"], options.Select(static option => option.GetProperty("value").GetProperty("defending_player_id").GetString()));
        var envoyId = options[0].GetProperty("value").GetProperty("attacker_id").GetString()!;
        Assert.All(options, option =>
        {
            Assert.Equal(envoyId, option.GetProperty("value").GetProperty("attacker_id").GetString());
            Assert.Equal(HumanCommander, option.GetProperty("label").GetString());
        });
        var actionId = declare.Action.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();
        var lifeBefore = Life(session, "p2");

        (object Choices, string Reason)[] cases =
        [
            (new { attackers = new[] { new { attacker_id = envoyId, defending_player_id = "p1" } } }, RulesErrorCodes.SelfAttack),
            (new { attackers = new[] { options[0].GetProperty("value"), options[1].GetProperty("value") } }, RulesErrorCodes.DuplicateAttacker),
            (new { attackers = "p2" }, RulesErrorCodes.UnexpectedActionArgs),
            (new { blockers = Array.Empty<object>() }, RulesErrorCodes.UnexpectedActionArgs),
        ];
        foreach (var (choices, reason) in cases)
        {
            using var response = await ActAsync(browser, sessionId, StateHash(session), actionId, choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(reason, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(
            browser,
            sessionId,
            StateHash(session),
            actionId,
            choices: new { attackers = new[] { options[0].GetProperty("value") } })));
        Assert.Equal(
            RulesValue.Map([("attackers", RulesValue.List([RulesValue.Map([("attacker_id", envoyId), ("defending_player_id", "p2")])]))]),
            host.State(sessionId).ActionLog[logLength].EngineInput);
        Assert.True(PlaytestDriver.Battlefield(host.Session, host.State(sessionId), HumanCommander).Tapped);

        var damage = Assert.Single(session.GetProperty("legalActions").EnumerateArray());
        Assert.Equal("assign_combat_damage", damage.GetProperty("type").GetString());
        var dealt = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), damage.GetProperty("id").GetString()!));
        Assert.Equal(lifeBefore - 2, Life(dealt.GetProperty("session"), "p2"));
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A block: Seat 2 casts Gruul Envoy and, with an opponent policy that attacks the human with
    /// every creature, attacks on its next turn; the human's block declaration publishes an
    /// optional <c>blockers</c> input carried by <c>blockers</c>. A row outside the options and
    /// <c>attackers</c> on this action are each rejected with their reason and change nothing; the
    /// published block applies, and combat damage leaves the human's life as it was and marks 2
    /// damage on each Envoy.
    /// </summary>
    [Fact]
    public async Task ABlockDeclaresOnlyAPublishedRow()
    {
        using var host = PlaytestHttpTestHost.Create(services: static services => services.AddSingleton<IPlaytestOpponentPolicy>(new AttackingPolicy(new OpponentPolicy())));
        host.Readiness.PinnedSeed = LandPlaySeed;
        host.Readiness.Libraries[ScriptedPlaytestReadiness.HumanDeck] = [new("forest", 40)];
        host.Readiness.Libraries[ScriptedPlaytestReadiness.Opponents[0]] = [new("mountain", 40)];
        host.Readiness.Libraries[ScriptedPlaytestReadiness.Opponents[1]] = [new("skyline-gull", 40)];
        host.Readiness.Libraries[ScriptedPlaytestReadiness.Opponents[2]] = [new("ember-imp", 40)];
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = await StartAsync(browser);
        var sessionId = SessionId(session);
        var declare = await UntilCommanderActionAsync(browser, session, "declare_blockers");
        session = declare.Session;
        var input = Assert.Single(declare.Action.GetProperty("inputs").EnumerateArray());
        Assert.Equal("blockers", input.GetProperty("key").GetString());
        Assert.Equal(PlaytestRequestFields.Blockers, input.GetProperty("choice").GetString());
        Assert.False(input.GetProperty("required").GetBoolean());
        var option = Assert.Single(input.GetProperty("options").EnumerateArray());
        Assert.Equal(HumanCommander, option.GetProperty("label").GetString());
        var envoyId = option.GetProperty("value").GetProperty("blocker_id").GetString()!;
        var attackerId = option.GetProperty("value").GetProperty("attacker_id").GetString()!;
        var actionId = declare.Action.GetProperty("id").GetString()!;
        var logLength = session.GetProperty("actionLog").GetArrayLength();
        var lifeBefore = Life(session, "p1");

        (object Choices, string Reason)[] cases =
        [
            (new { blockers = new[] { new { blocker_id = envoyId, attacker_id = envoyId } } }, RulesErrorCodes.UnknownAttacker),
            (new { attackers = Array.Empty<object>() }, RulesErrorCodes.UnexpectedActionArgs),
        ];
        foreach (var (choices, reason) in cases)
        {
            using var response = await ActAsync(browser, sessionId, StateHash(session), actionId, choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(reason, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);
        Assert.Equal(logLength, host.State(sessionId).ActionLog.Count);

        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(
            browser,
            sessionId,
            StateHash(session),
            actionId,
            choices: new { blockers = new[] { option.GetProperty("value") } })));
        Assert.Equal(
            RulesValue.Map([("blockers", RulesValue.List([RulesValue.Map([("blocker_id", envoyId), ("attacker_id", attackerId)])]))]),
            host.State(sessionId).ActionLog[logLength].EngineInput);

        // Both Envoys are 2/2 commanders, so both die. Seat 2 is active and chooses first: the
        // policy returns its Envoy to the command zone. Then the human owes the same choice, and
        // it is the human's only choice.
        Assert.Equal("complete", session.GetProperty("table").GetProperty("combatPhase").GetString());
        Assert.Equal(lifeBefore, Life(session, "p1"));
        Assert.Contains(Player(session, "p2").GetProperty("command").EnumerateArray(), static card => card.GetProperty("name").GetString() == "Gruul Envoy");
        Assert.Contains(Player(session, "p1").GetProperty("graveyard").EnumerateArray(), static card => card.GetProperty("name").GetString() == HumanCommander);
        var zoneChoices = session.GetProperty("legalActions").EnumerateArray().ToArray();
        Assert.Equal(["choose_commander_zone", "choose_commander_zone"], zoneChoices.Select(static action => action.GetProperty("type").GetString()));
        Assert.All(zoneChoices, static action => Assert.Equal(HumanCommander, action.GetProperty("objectName").GetString()));
        var returnId = zoneChoices[0].GetProperty("id").GetString()!;
        Assert.EndsWith(":command", returnId, StringComparison.Ordinal);

        session = await UntilHumanChoiceAsync(browser, await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), returnId)));
        var returned = Player(session, "p1").GetProperty("command").EnumerateArray()
            .Single(static card => card.GetProperty("name").GetString() == HumanCommander);
        Assert.Equal(0, returned.GetProperty("damage").GetInt32());
        Assert.DoesNotContain(Player(session, "p1").GetProperty("graveyard").EnumerateArray(), static card => card.GetProperty("name").GetString() == HumanCommander);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// Plays the human on a library of Forests until it has a legal action of
    /// <paramref name="type"/> with a published option: it plays a land whenever it can, and in
    /// its own precombat main phase with an empty stack taps a Forest and casts Simic Envoy from
    /// the command zone; otherwise it acts passively, declaring no attackers or blockers.
    /// </summary>
    private static async Task<(JsonElement Session, JsonElement Action)> UntilCommanderActionAsync(
        AccountBrowser browser,
        JsonElement session,
        string type)
    {
        for (var guard = 0; guard < 200; guard++)
        {
            var actions = session.GetProperty("legalActions").EnumerateArray().ToArray();
            var wanted = actions.FirstOrDefault(action =>
                action.GetProperty("type").GetString() == type &&
                action.GetProperty("inputs").EnumerateArray().Any(static input => input.GetProperty("options").GetArrayLength() > 0));
            if (wanted.ValueKind == JsonValueKind.Object)
            {
                return (session, wanted.Clone());
            }

            var next = Find(actions, "play_land")
                ?? Find(actions, "cast_spell", HumanCommander)
                ?? (CommanderWaits(session) ? Find(actions, "activate_mana_ability", "Forest") : null)
                ?? PassiveOrder.Select(passiveType => Find(actions, passiveType)).First(static action => action is not null)!.Value;
            Assert.All(next.GetProperty("inputs").EnumerateArray(), static input => Assert.False(input.GetProperty("required").GetBoolean()));
            var applied = await AppliedAsync(await ActAsync(browser, SessionId(session), StateHash(session), next.GetProperty("id").GetString()!));
            session = await UntilHumanChoiceAsync(browser, applied);
        }

        Assert.Fail($"p1 never had a {type} action with a published option.");
        return default;
    }

    /// <summary>True in the human's own precombat main phase, with an empty stack, while Simic Envoy is still in its command zone.</summary>
    private static bool CommanderWaits(JsonElement session)
    {
        var table = session.GetProperty("table");
        return table.GetProperty("activePlayerId").GetString() == "p1" &&
            table.GetProperty("step").GetString() == "precombat_main" &&
            table.GetProperty("stack").GetArrayLength() == 0 &&
            Player(session, "p1").GetProperty("command").EnumerateArray().Any(static card => card.GetProperty("name").GetString() == HumanCommander);
    }

    /// <summary>The first action of <paramref name="type"/>, about <paramref name="objectName"/> when one is given.</summary>
    private static JsonElement? Find(JsonElement[] actions, string type, string? objectName = null)
    {
        foreach (var action in actions)
        {
            if (action.GetProperty("type").GetString() == type &&
                (objectName is null || action.GetProperty("objectName").GetString() == objectName))
            {
                return action;
            }
        }

        return null;
    }

    private static JsonElement Player(JsonElement session, string playerId) =>
        session.GetProperty("players").EnumerateArray().Single(player => player.GetProperty("playerId").GetString() == playerId);

    private static long Life(JsonElement session, string playerId) => Player(session, playerId).GetProperty("life").GetInt64();

    /// <summary>
    /// A host whose human library is <paramref name="land"/> and <paramref name="other"/>, twenty
    /// each, against the session port's land-play opponents, on a pinned seed.
    /// </summary>
    private static PlaytestHttpTestHost LandPlayHost(string seed, string land, string other)
    {
        var host = PlaytestHttpTestHost.Create();
        host.Readiness.PinnedSeed = seed;
        host.Readiness.Libraries[ScriptedPlaytestReadiness.HumanDeck] = [new(land, 20), new(other, 20)];
        string[] opponentCards = ["archive-courier", "skyline-gull", "ember-imp"];
        for (var index = 0; index < opponentCards.Length; index++)
        {
            host.Readiness.Libraries[ScriptedPlaytestReadiness.Opponents[index]] = [new(opponentCards[index], 40)];
        }

        return host;
    }

    /// <summary>
    /// An AI failure on the second AI decision after the human keeps: the command answers
    /// <c>200</c> with <c>ai_failed</c>, one AI step, and the failure code; the human's entry and
    /// the first AI step stay in the log; and a retry with the same command identifier replays.
    /// </summary>
    [Fact]
    public async Task AnAiFailureKeepsTheHumansActionAndTheStepsBeforeIt()
    {
        var policy = new FailingOnSecondDecisionPolicy();
        using var host = PlaytestHttpTestHost.Create(services: services => services.AddSingleton<IPlaytestOpponentPolicy>(policy));
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var commandId = Guid.NewGuid();

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), "keep_hand", commandId));

        Assert.Equal(2, policy.Decisions);
        Assert.Equal(PlaytestStopReasons.AiFailed, applied.GetProperty("stopReason").GetString());
        Assert.Equal(1, applied.GetProperty("aiSteps").GetInt32());
        Assert.Equal(FailingOnSecondDecisionPolicy.FailureCode, applied.GetProperty("aiFailureReason").GetString());
        var session = applied.GetProperty("session");
        Assert.Equal(PlaytestStopReasons.AiFailed, session.GetProperty("stopReason").GetString());
        var log = session.GetProperty("actionLog").EnumerateArray().ToArray();
        Assert.Equal(["p1", "p2"], log.Select(static entry => entry.GetProperty("playerId").GetString()));
        Assert.Equal("keep_hand", log[0].GetProperty("actionId").GetString());
        Assert.Equal(StateHash(start), log[0].GetProperty("stateHashBefore").GetString());
        Assert.Equal(StateHash(session), log[1].GetProperty("stateHashAfter").GetString());
        Assert.Equal(StateHash(session), host.State(sessionId).StateHash);

        using (var retry = await ActAsync(browser, sessionId, StateHash(start), "keep_hand", commandId))
        {
            using var replayed = await OkAsync(retry);
            Assert.True(replayed.RootElement.GetProperty("replayed").GetBoolean());
            Assert.Equal(0, replayed.RootElement.GetProperty("aiSteps").GetInt32());
            Assert.Equal(PlaytestStopReasons.AiFailed, replayed.RootElement.GetProperty("stopReason").GetString());
            Assert.Equal(StateHash(session), StateHash(replayed.RootElement.GetProperty("session")));
        }

        Assert.Equal(2, policy.Decisions);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// Acts as a passive human (keep, draw, or pass, each without a required input) until
    /// <c>p1</c> has a legal action of <paramref name="type"/> about <paramref name="objectName"/>.
    /// </summary>
    private static async Task<(JsonElement Session, JsonElement Action)> UntilHumanActionAsync(
        AccountBrowser browser,
        JsonElement session,
        string type,
        string objectName)
    {
        for (var guard = 0; guard < 60; guard++)
        {
            var actions = session.GetProperty("legalActions").EnumerateArray().ToArray();
            var wanted = actions.FirstOrDefault(action =>
                action.GetProperty("type").GetString() == type && action.GetProperty("objectName").GetString() == objectName);
            if (wanted.ValueKind == JsonValueKind.Object)
            {
                return (session, wanted.Clone());
            }

            var passive = PassiveOrder
                .Select(passiveType => actions.FirstOrDefault(action => action.GetProperty("type").GetString() == passiveType))
                .First(static action => action.ValueKind == JsonValueKind.Object);
            Assert.All(passive.GetProperty("inputs").EnumerateArray(), static input => Assert.False(input.GetProperty("required").GetBoolean()));
            var applied = await AppliedAsync(await ActAsync(browser, SessionId(session), StateHash(session), passive.GetProperty("id").GetString()!));
            session = await UntilHumanChoiceAsync(browser, applied);
        }

        Assert.Fail($"p1 never had a {type} action about {objectName}.");
        return default;
    }

    /// <summary>
    /// The real opponent policy, except that a seat attacks the human with every creature that
    /// can, so the human has a block to declare.
    /// </summary>
    private sealed class AttackingPolicy(IPlaytestOpponentPolicy inner) : IPlaytestOpponentPolicy
    {
        public RulesResult<PlaytestAiDecision> Choose(PlaytestAiDecisionContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            var declare = context.LegalActions.FirstOrDefault(static action => action.Type == "declare_attackers");
            var rows = declare?.Inputs
                .Where(static input => input.Key == "attackers")
                .SelectMany(static input => input.Options)
                .Where(static option => option.Value is RulesMap map &&
                    map.Entries.TryGetValue("defending_player_id", out var defender) &&
                    defender is RulesText { Value: "p1" })
                .Select(static option => option.Value)
                .ToImmutableArray() ?? [];
            if (declare is null || rows.IsEmpty)
            {
                return inner.Choose(context);
            }

            return RulesResult.Success(new PlaytestAiDecision(
                context.PlayerId,
                declare.Id,
                "attack_the_human",
                450,
                RulesValue.Map([("attackers", RulesValue.List(rows))])));
        }
    }

    /// <summary>An opponent policy whose first decision keeps the opening hand and whose second fails.</summary>
    private sealed class FailingOnSecondDecisionPolicy : IPlaytestOpponentPolicy
    {
        public static readonly string FailureCode = PlaytestRulesErrors.InvalidSeed().Code;

        private int _decisions;

        public int Decisions => Volatile.Read(ref _decisions);

        public RulesResult<PlaytestAiDecision> Choose(PlaytestAiDecisionContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            if (Interlocked.Increment(ref _decisions) > 1)
            {
                return RulesResult.Failure<PlaytestAiDecision>(PlaytestRulesErrors.InvalidSeed());
            }

            var keep = context.LegalActions.Single(static action => action.Type == "keep_hand");
            return RulesResult.Success(new PlaytestAiDecision(context.PlayerId, keep.Id, "keep_opening_hand", 1_000, RulesValue.EmptyMap));
        }
    }
}
