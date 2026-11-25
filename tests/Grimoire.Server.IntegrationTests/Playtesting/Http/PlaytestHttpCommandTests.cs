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

    private static readonly string[] PassiveOrder = ["keep_hand", "draw", "pass_priority"];

    /// <summary>
    /// The old <c>deck_live_test.exs</c> test "rejects forged playtest actions that need browser
    /// input": after two mulligans the human's only action is <c>bottom_hand</c>, whose
    /// <c>object_ids</c> input no browser choice carries. Posting it without choices, or with a
    /// choice the browser does not have, is rejected with the engine's reason, and the state hash
    /// and the log stay as they were.
    /// </summary>
    [Fact]
    public async Task ABottomHandWithoutItsBrowserInputIsRejected()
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
            (new { objectIds = new[] { hand } }, RulesErrorCodes.UnexpectedActionArgs),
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
