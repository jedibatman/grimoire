using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text.Json;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using static Grimoire.Server.IntegrationTests.Playtesting.Http.PlaytestHttp;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// The concurrency rows of design Decision 17 through the transport: parallel commands from one
/// view, duplicate command identifiers, a retry after a later command, a reused identifier with
/// another body, the pinned check order (a forged choice on a stale deck answers <c>422</c>
/// without reading decks), stale and unavailable decks, a read during a command, a gate
/// timeout, removal while a command holds the gate, continue, and parallel starts at both caps.
/// Each case ends by replaying the surviving session to every retained hash.
/// </summary>
public sealed class PlaytestHttpConcurrencyTests
{
    [Fact]
    public async Task FiftyParallelCommandsFromOneViewApplyOnce()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var action = SimpleAction(start);

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => ActAsync(browser, sessionId, StateHash(start), action)));

        try
        {
            var applied = Assert.Single(responses, static response => response.StatusCode == HttpStatusCode.OK);
            using var body = await OkAsync(applied);
            var published = StateHash(body.RootElement.GetProperty("session"));
            Assert.NotEqual(StateHash(start), published);
            foreach (var response in responses.Where(response => response != applied))
            {
                using var conflict = await ProblemAsync(response, HttpStatusCode.Conflict, PlaytestProblemTypes.StateConflict);
                Assert.Equal(published, StateHash(conflict.RootElement.GetProperty(PlaytestProblemTypes.CurrentMember)));
            }
        }
        finally
        {
            Dispose(responses);
        }

        AssertReplays(host, sessionId);
    }

    [Fact]
    public async Task DuplicateCommandIdentifiersApplyOnceAndReplayTheRest()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var commandId = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId)));

        try
        {
            var bodies = new List<JsonElement>();
            foreach (var response in responses)
            {
                using var body = await OkAsync(response);
                bodies.Add(body.RootElement.Clone());
            }

            Assert.Single(bodies, static body => !body.GetProperty("replayed").GetBoolean());
            Assert.Single(bodies.Select(static body => StateHash(body.GetProperty("session"))).Distinct(StringComparer.Ordinal));
            Assert.All(
                bodies.Where(static body => body.GetProperty("replayed").GetBoolean()),
                static body => Assert.Equal(0, body.GetProperty("aiSteps").GetInt32()));
        }
        finally
        {
            Dispose(responses);
        }

        Assert.Equal(1, host.Freshness.Calls);
        AssertReplays(host, sessionId);
    }

    /// <summary>A retry of an applied command after a later one replays the current read model, even with its old hash.</summary>
    [Fact]
    public async Task ARetryAfterALaterCommandReplaysTheCurrentState()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var first = Guid.NewGuid();

        var afterFirst = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), first));
        var session = await UntilHumanChoiceAsync(browser, afterFirst);
        var afterSecond = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(session), SimpleAction(session)));

        using var retry = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), first);
        using var replayed = await OkAsync(retry);

        Assert.True(replayed.RootElement.GetProperty("replayed").GetBoolean());
        Assert.Equal(0, replayed.RootElement.GetProperty("aiSteps").GetInt32());
        Assert.Equal(StateHash(afterSecond.GetProperty("session")), StateHash(replayed.RootElement.GetProperty("session")));
        Assert.Equal(
            afterSecond.GetProperty("session").GetProperty("stopReason").GetString(),
            replayed.RootElement.GetProperty("stopReason").GetString());
        AssertReplays(host, sessionId);
    }

    [Fact]
    public async Task AReusedCommandIdentifierWithAnotherBodyConflicts()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var commandId = Guid.NewGuid();
        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId));
        var current = StateHash(applied.GetProperty("session"));

        // Another action, other choices, another expected hash, and a continue under the same identifier.
        foreach (var response in new[]
                 {
                     await ActAsync(browser, sessionId, StateHash(start), "mulligan", commandId),
                     await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId, new { scryBottom = true }),
                     await ActAsync(browser, sessionId, current, SimpleAction(start), commandId),
                     await AdvanceAsync(browser, sessionId, StateHash(start), commandId),
                 })
        {
            using (response)
            {
                using var _ = await ProblemAsync(response, HttpStatusCode.Conflict, PlaytestProblemTypes.CommandReused);
            }
        }

        Assert.Equal(current, host.State(sessionId).StateHash);
        AssertReplays(host, sessionId);
    }

    /// <summary>Only applied commands enter the ledger, so a rejected command's identifier may apply later.</summary>
    [Fact]
    public async Task ARejectedCommandIsEvaluatedAgainOnRetry()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var commandId = Guid.NewGuid();

        using (var forged = await ActAsync(browser, sessionId, StateHash(start), "forged_action", commandId))
        {
            using var problem = await ProblemAsync(forged, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal("illegal_action_id", problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId));
        Assert.False(applied.GetProperty("replayed").GetBoolean());
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// Check 5 runs before check 6: a forged choice or an undeclared key on a session whose deck
    /// changed answers <c>422</c>, the freshness check never runs, and the session stays live.
    /// </summary>
    [Fact]
    public async Task AForgedChoiceOnAStaleDeckIsRejectedBeforeFreshness()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        host.Freshness.Answer = static () => new PlaytestFreshness.Stale([ScriptedPlaytestReadiness.HumanDeck]);

        foreach (var choices in new object[] { new { targetObjectId = "p2:hand:0" }, new { seat = "p2" }, new { xValue = 3 } })
        {
            using var response = await ActAsync(browser, sessionId, StateHash(start), "keep_hand", choices: choices);
            using var problem = await ProblemAsync(response, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal("unexpected_action_args", problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        using (var forged = await ActAsync(browser, sessionId, StateHash(start), "forged_action"))
        {
            using var problem = await ProblemAsync(forged, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal("illegal_action_id", problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(0, host.Freshness.Calls);
        Assert.Equal(StateHash(start), host.State(sessionId).StateHash);
        AssertReplays(host, sessionId);
    }

    /// <summary>Check 4 runs before check 5: a stale expected hash conflicts even with a forged action.</summary>
    [Fact]
    public async Task AStaleExpectedHashConflictsBeforeTheActionIsResolved()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);

        using var response = await ActAsync(browser, sessionId, "stale-state", "forged_action");

        using var problem = await ProblemAsync(response, HttpStatusCode.Conflict, PlaytestProblemTypes.StateConflict);
        Assert.Equal(StateHash(start), StateHash(problem.RootElement.GetProperty(PlaytestProblemTypes.CurrentMember)));
        Assert.Equal(sessionId, SessionId(problem.RootElement.GetProperty(PlaytestProblemTypes.CurrentMember)));
    }

    /// <summary>
    /// A changed deck makes the session stale: <c>409</c> with the sorted identifiers, the session
    /// is removed with nothing applied, and every later request is the uniform <c>404</c>.
    /// </summary>
    [Fact]
    public async Task AStaleDeckRemovesTheSession()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        ImmutableArray<Guid> stale = [.. ScriptedPlaytestReadiness.Opponents.Take(2).Append(ScriptedPlaytestReadiness.HumanDeck).Order()];
        host.Freshness.Answer = () => new PlaytestFreshness.Stale(stale);

        using (var response = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start)))
        {
            using var problem = await ProblemAsync(response, HttpStatusCode.Conflict, PlaytestProblemTypes.Stale);
            Assert.Equal(
                stale,
                problem.RootElement.GetProperty(PlaytestProblemTypes.StaleDeckIdsMember).EnumerateArray().Select(static id => id.GetGuid()));
        }

        Assert.Null(host.Store.Find(PlaytestHttpTestHost.OwnerId, sessionId));
        using (var read = await ReadAsync(browser, sessionId))
        {
            using var _ = await ProblemAsync(read, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
        }

        using (var again = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start)))
        {
            using var _ = await ProblemAsync(again, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
        }
    }

    /// <summary>Unavailable decks answer <c>503</c> and leave the session live and unchanged; the command is not recorded.</summary>
    [Fact]
    public async Task UnavailableDecksLeaveTheSessionLive()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var commandId = Guid.NewGuid();
        host.Freshness.Answer = static () => new PlaytestFreshness.DecksUnavailable(DecksState.Absent);

        using (var response = await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId))
        {
            using var problem = await ProblemAsync(response, HttpStatusCode.ServiceUnavailable, PlaytestSharedProblemTypes.DecksUnavailable);
            Assert.Equal("absent", problem.RootElement.GetProperty(PlaytestSharedProblemTypes.DecksStateMember).GetString());
        }

        Assert.Equal(StateHash(start), host.State(sessionId).StateHash);
        host.Freshness.Answer = static () => new PlaytestFreshness.Fresh();
        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start), commandId));
        Assert.False(applied.GetProperty("replayed").GetBoolean());
        AssertReplays(host, sessionId);
    }

    /// <summary>A read takes the published state without the gate, so it answers while a command is held.</summary>
    [Fact]
    public async Task AReadDuringACommandSeesThePublishedState()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Freshness.Hold = hold;
        var entered = host.Freshness.Entered.Task;

        var command = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        using (var read = await ReadAsync(browser, sessionId))
        {
            using var body = await OkAsync(read);
            Assert.Equal(StateHash(start), StateHash(body.RootElement));
        }

        hold.SetResult();
        var applied = await AppliedAsync(await command);
        using (var after = await ReadAsync(browser, sessionId))
        {
            using var body = await OkAsync(after);
            Assert.Equal(StateHash(applied.GetProperty("session")), StateHash(body.RootElement));
        }

        AssertReplays(host, sessionId);
    }

    /// <summary>A command that waits 10 seconds for the gate answers <c>409</c> with the current read model and applies nothing.</summary>
    [Fact]
    public async Task AGateTimeoutIsAStateConflict()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Freshness.Hold = hold;
        var entered = host.Freshness.Entered.Task;

        var held = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        var waiting = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await host.StoreClock.WhenTimers(2).WaitAsync(TestContext.Current.CancellationToken);
        host.Clock.Advance(PlaytestSessionStore<PlaytestSessionState>.GateTimeout);

        using (var timedOut = await waiting)
        {
            using var problem = await ProblemAsync(timedOut, HttpStatusCode.Conflict, PlaytestProblemTypes.StateConflict);
            Assert.Equal(StateHash(start), StateHash(problem.RootElement.GetProperty(PlaytestProblemTypes.CurrentMember)));
        }

        hold.SetResult();
        await AppliedAsync(await held);
        Assert.Equal(1, host.Freshness.Calls);
        AssertReplays(host, sessionId);
    }

    /// <summary>A delete never waits for the gate; the held command finds the session gone, publishes nothing, and answers <c>404</c>.</summary>
    [Fact]
    public async Task ADeleteWhileACommandHoldsTheGateWins()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Freshness.Hold = hold;
        var entered = host.Freshness.Entered.Task;

        var held = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        var queued = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await host.StoreClock.WhenTimers(2).WaitAsync(TestContext.Current.CancellationToken);
        using (var deleted = await DeleteAsync(browser, sessionId))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        hold.SetResult();
        foreach (var response in new[] { await held, await queued })
        {
            using (response)
            {
                using var _ = await ProblemAsync(response, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
            }
        }

        using var read = await ReadAsync(browser, sessionId);
        using var gone = await ProblemAsync(read, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
    }

    /// <summary>A deck change that lands while an action is held is seen by that action: stale, removed, and never applied.</summary>
    [Fact]
    public async Task ADeckChangeRacingAnActionIsStaleOrAppliedNeverBoth()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Freshness.Hold = hold;
        var entered = host.Freshness.Entered.Task;

        var held = ActAsync(browser, sessionId, StateHash(start), SimpleAction(start));
        await entered.WaitAsync(TestContext.Current.CancellationToken);
        host.Freshness.Answer = static () => new PlaytestFreshness.Stale([ScriptedPlaytestReadiness.HumanDeck]);
        hold.SetResult();

        using (var response = await held)
        {
            using var _ = await ProblemAsync(response, HttpStatusCode.Conflict, PlaytestProblemTypes.Stale);
        }

        Assert.Null(host.Store.Find(PlaytestHttpTestHost.OwnerId, sessionId));

        // The other order: an action that applied before the change, then the next one is stale.
        host.Freshness.Answer = static () => new PlaytestFreshness.Fresh();
        var next = await StartAsync(browser);
        var applied = await AppliedAsync(await ActAsync(browser, SessionId(next), StateHash(next), SimpleAction(next)));
        AssertReplays(host, SessionId(next));
        var session = await UntilHumanChoiceAsync(browser, applied);
        host.Freshness.Answer = static () => new PlaytestFreshness.Stale([ScriptedPlaytestReadiness.HumanDeck]);
        using var later = await ActAsync(browser, SessionId(next), StateHash(session), SimpleAction(session));
        using var stale = await ProblemAsync(later, HttpStatusCode.Conflict, PlaytestProblemTypes.Stale);
    }

    /// <summary>Continue runs only after <c>budget_exhausted</c>; otherwise <c>nothing_to_advance</c>, before any deck is read.</summary>
    [Fact]
    public async Task ContinueWithoutAnExhaustedBudgetHasNothingToAdvance()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var start = await StartAsync(browser);
        var sessionId = SessionId(start);

        using (var fresh = await AdvanceAsync(browser, sessionId, StateHash(start)))
        {
            using var problem = await ProblemAsync(fresh, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(PlaytestProblemTypes.NothingToAdvance, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        var applied = await AppliedAsync(await ActAsync(browser, sessionId, StateHash(start), SimpleAction(start)));
        var session = await UntilHumanChoiceAsync(browser, applied);
        var freshnessCalls = host.Freshness.Calls;
        using (var human = await AdvanceAsync(browser, sessionId, StateHash(session)))
        {
            using var problem = await ProblemAsync(human, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal(PlaytestProblemTypes.NothingToAdvance, problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        Assert.Equal(freshnessCalls, host.Freshness.Calls);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// A continue after <c>budget_exhausted</c> runs one more budget under the gate and the
    /// freshness check. The session is registered with one AI step taken of the three pending,
    /// so the human has no action and continue finishes the AI's choices.
    /// </summary>
    [Fact]
    public async Task ContinueAfterAnExhaustedBudgetAdvancesTheAi()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var session = host.Session;
        var kept = session.ApplyHumanAction(
            session.Start(PlaytestGameFixtures.Table("budget-seed")).Value!,
            "keep_hand",
            Grimoire.GameRules.Canonical.RulesValue.EmptyMap).Value!;
        var partial = session.AdvanceAi(kept, 1);
        Assert.Equal(PlaytestStopReasons.BudgetExhausted, partial.StopReason);
        var sessionId = Assert.IsType<PlaytestRegistration<PlaytestSessionState>.Registered>(
            host.Store.Register(PlaytestHttpTestHost.OwnerId, ScriptedPlaytestReadiness.HumanDeck, partial.State)).Session.SessionId;

        JsonElement exhausted;
        using (var read = await ReadAsync(browser, sessionId))
        {
            using var body = await OkAsync(read);
            exhausted = body.RootElement.Clone();
        }

        Assert.Equal(PlaytestStopReasons.BudgetExhausted, exhausted.GetProperty("stopReason").GetString());
        Assert.Empty(ActionIds(exhausted));
        using (var noAction = await ActAsync(browser, sessionId, StateHash(exhausted), "keep_hand"))
        {
            using var problem = await ProblemAsync(noAction, (HttpStatusCode)422, PlaytestProblemTypes.ActionRejected);
            Assert.Equal("illegal_action_id", problem.RootElement.GetProperty(PlaytestProblemTypes.ReasonMember).GetString());
        }

        var advanced = await AppliedAsync(await AdvanceAsync(browser, sessionId, StateHash(exhausted)));

        Assert.Equal(2, advanced.GetProperty("aiSteps").GetInt32());
        Assert.Equal(PlaytestStopReasons.HumanChoice, advanced.GetProperty("stopReason").GetString());
        Assert.Equal(PlaytestStopReasons.HumanChoice, advanced.GetProperty("session").GetProperty("stopReason").GetString());
        Assert.NotEmpty(ActionIds(advanced.GetProperty("session")));
        Assert.Equal(1, host.Freshness.Calls);
        AssertReplays(host, sessionId);
    }

    /// <summary>
    /// Parallel starts at both caps: with 14 other sessions live, four parallel starts by one owner
    /// give exactly two sessions and two <c>503</c> capacity answers with <c>Retry-After: 60</c>; no
    /// other owner's session is evicted. A fourth session of one owner evicts their least recent.
    /// </summary>
    [Fact]
    public async Task ParallelStartsRespectBothCaps()
    {
        using var host = PlaytestHttpTestHost.Create();
        using var client = host.CreateClient();
        var browser = await host.CreateBrowserAsync(client);
        var others = Enumerable.Range(0, 14)
            .Select(index => new Guid(string.Create(CultureInfo.InvariantCulture, $"7000{index:D4}-0000-4000-8000-000000000000")))
            .ToArray();
        var started = host.Session.Start(PlaytestGameFixtures.Table("cap-seed")).Value!;
        var foreign = others
            .Select(owner => (Owner: owner, Id: Assert.IsType<PlaytestRegistration<PlaytestSessionState>.Registered>(
                host.Store.Register(owner, ScriptedPlaytestReadiness.HumanDeck, started)).Session.SessionId))
            .ToArray();

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            SendAsync(browser, HttpMethod.Post, DeckPath(ScriptedPlaytestReadiness.HumanDeck, "/sessions"), TableBody())));
        try
        {
            Assert.Equal(2, responses.Count(static response => response.StatusCode == HttpStatusCode.Created));
            foreach (var refused in responses.Where(static response => response.StatusCode != HttpStatusCode.Created))
            {
                using var _ = await ProblemAsync(refused, HttpStatusCode.ServiceUnavailable, PlaytestProblemTypes.Capacity);
                Assert.Equal("60", Assert.Single(refused.Headers.GetValues("Retry-After")));
            }
        }
        finally
        {
            Dispose(responses);
        }

        Assert.All(foreign, entry => Assert.NotNull(host.Store.Find(entry.Owner, entry.Id)));

        // Free slots, then the owner's fourth start evicts their least recently touched session.
        foreach (var entry in foreign.Take(5))
        {
            Assert.True(host.Store.Remove(entry.Owner, entry.Id));
        }

        var owned = new List<string>();
        for (var index = 0; index < 4; index++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(1));
            owned.Add(SessionId(await StartAsync(browser)));
        }

        Assert.Null(host.Store.Find(PlaytestHttpTestHost.OwnerId, owned[0]));
        using var evicted = await ReadAsync(browser, owned[0]);
        using var notFound = await ProblemAsync(evicted, HttpStatusCode.NotFound, PlaytestProblemTypes.SessionNotFound);
        Assert.All(foreign.Skip(5), entry => Assert.NotNull(host.Store.Find(entry.Owner, entry.Id)));
    }

    /// <summary>Continues while the AI stopped on its budget, so the next choice is the human's.</summary>
    internal static async Task<JsonElement> UntilHumanChoiceAsync(AccountBrowser browser, JsonElement command)
    {
        var session = command.GetProperty("session").Clone();
        for (var guard = 0; guard < 20 && session.GetProperty("stopReason").GetString() == PlaytestStopReasons.BudgetExhausted; guard++)
        {
            var advanced = await AppliedAsync(await AdvanceAsync(browser, SessionId(session), StateHash(session)));
            session = advanced.GetProperty("session").Clone();
        }

        Assert.Equal(PlaytestStopReasons.HumanChoice, session.GetProperty("stopReason").GetString());
        return session;
    }

    /// <summary>A <c>200</c> command answer that applied, disposed after reading.</summary>
    internal static async Task<JsonElement> AppliedAsync(HttpResponseMessage response)
    {
        using (response)
        {
            using var body = await OkAsync(response);
            Assert.False(body.RootElement.GetProperty("replayed").GetBoolean());
            return body.RootElement.Clone();
        }
    }

    /// <summary>The live session replays from its inputs to its current hash.</summary>
    internal static void AssertReplays(PlaytestHttpTestHost host, string sessionId)
    {
        var state = host.State(sessionId);
        var replayed = host.Session.Replay(state);
        Assert.True(replayed.IsSuccess, replayed.Error?.Code);
        Assert.Equal(state.StateHash, replayed.Value!.StateHash);
    }

    private static void Dispose(IEnumerable<HttpResponseMessage> responses)
    {
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}
