using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using static Grimoire.Server.IntegrationTests.Playtesting.Sessions.PlaytestSessionStoreLifecycleTests;
using static Grimoire.Server.IntegrationTests.Playtesting.Sessions.SessionIds;
using CapacityReached = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestRegistration<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState>.CapacityReached;
using Outcome = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestCommandOutcome<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState, string>;
using Registered = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestRegistration<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState>.Registered;
using Step = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestCommandStep<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState, string>;

namespace Grimoire.Server.IntegrationTests.Playtesting.Sessions;

/// <summary>
/// Commands under the session gate: the check order (gate, live entry, ledger, expected hash,
/// body), what enters the ledger, publishing only while live, the gate timeout, a race from
/// one view, and every removal path while a command holds the gate.
/// </summary>
public sealed class PlaytestSessionStoreCommandTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>How a held session leaves the store.</summary>
    public enum Removal
    {
        Delete,
        Evict,
        Expire,
        Sweep
    }

    /// <summary>What a held body decides once released.</summary>
    public enum HeldStep
    {
        Publish,
        Decline,
        Remove
    }

    [Fact]
    public async Task AnAppliedCommandPublishesTheNextStateAndEntersTheLedger()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();

        var applied = Assert.IsType<Outcome.Applied>(await Execute(harness, session, Command(1), "h0", body.Publish("h1")));

        Assert.Equal(("h1", "applied h1"), (applied.State.StateHash, applied.Result));
        Assert.Same(applied.State, harness.Store.Find(Alice, session)!.State);
        var replayed = Assert.IsType<Outcome.Replayed>(await Execute(harness, session, Command(1), "h0", body.Publish("h2")));
        Assert.Same(applied.State, replayed.Current);
        Assert.Equal(1, body.Runs);
    }

    [Fact]
    public async Task AReplayAnswersTheCurrentStateEvenWithAnOldExpectedHash()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();
        await Execute(harness, session, Command(1), "h0", body.Publish("h1"));
        await Execute(harness, session, Command(2), "h1", body.Publish("h2"));

        var replayed = Assert.IsType<Outcome.Replayed>(await Execute(harness, session, Command(1), "h0", body.Publish("h9")));

        Assert.Equal("h2", replayed.Current.StateHash);
        Assert.Equal(2, body.Runs);
        Assert.Equal("h2", harness.Store.Find(Alice, session)!.State.StateHash);
    }

    [Fact]
    public async Task AReusedCommandIdWithAnotherDigestIsRefusedBeforeTheHash()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();
        await Execute(harness, session, Command(1, "first"), "h0", body.Publish("h1"));

        Assert.IsType<Outcome.CommandReused>(await Execute(harness, session, Command(1, "second"), "h1", body.Publish("h2")));
        Assert.IsType<Outcome.CommandReused>(await Execute(harness, session, Command(1, "second"), "h0", body.Publish("h2")));
        Assert.Equal(1, body.Runs);
        Assert.Equal("h1", harness.Store.Find(Alice, session)!.State.StateHash);
    }

    [Fact]
    public async Task AStaleExpectedHashConflictsAndARetriedRejectionIsEvaluatedAgain()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();

        var conflict = Assert.IsType<Outcome.StateConflict>(await Execute(harness, session, Command(1), "old", body.Publish("h1")));
        Assert.Equal("h0", conflict.Current.StateHash);
        Assert.Equal(0, body.Runs);

        Assert.IsType<Outcome.Applied>(await Execute(harness, session, Command(1), "h0", body.Publish("h1")));
        Assert.Equal(1, body.Runs);
    }

    [Fact]
    public async Task DeclinedAndRemovedCommandsPublishAndRecordNothing()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();

        var declined = Assert.IsType<Outcome.Declined>(await Execute(harness, session, Command(1), "h0", body.Decline()));
        Assert.Equal(("h0", "declined"), (declined.Current.StateHash, declined.Result));
        Assert.IsType<Outcome.Declined>(await Execute(harness, session, Command(1), "h0", body.Decline()));
        Assert.Equal(2, body.Runs);
        Assert.Equal("h0", harness.Store.Find(Alice, session)!.State.StateHash);

        harness.Clock.Advance(TimeSpan.FromSeconds(30));
        var removed = Assert.IsType<Outcome.Removed>(
            await Execute(harness, session, Command(1), "h0", body.Remove(PlaytestSessionEndReason.Stale)));

        Assert.Equal("removed", removed.Result);
        Assert.Equal(3, body.Runs);
        Assert.Null(harness.Store.Find(Alice, session));
        Assert.Equal(0, harness.Store.LiveCount);
        var ended = Assert.Single(harness.Events(2101));
        Assert.Equal(("stale", 0, 30d), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount"), Field<double>(ended, "ageSeconds")));
    }

    [Fact]
    public async Task TheLedgerKeepsOnlyTheLastSixteenAppliedCommands()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body();
        for (var index = 1; index <= 17; index++)
        {
            Assert.IsType<Outcome.Applied>(await Execute(harness, session, Command(index), $"h{index - 1}", body.Publish($"h{index}")));
        }

        Assert.IsType<Outcome.Replayed>(await Execute(harness, session, Command(2), "h1", body.Publish("x")));
        Assert.IsType<Outcome.Replayed>(await Execute(harness, session, Command(17), "h16", body.Publish("x")));
        Assert.Equal(17, body.Runs);

        // The oldest fell out, so it is evaluated again: a stale hash conflicts, a current one applies.
        Assert.IsType<Outcome.StateConflict>(await Execute(harness, session, Command(1), "h0", body.Publish("x")));
        Assert.IsType<Outcome.Applied>(await Execute(harness, session, Command(1), "h17", body.Publish("h18")));
        Assert.Equal(18, body.Runs);

        // Entering the ledger again evicted command 2 in turn.
        Assert.IsType<Outcome.StateConflict>(await Execute(harness, session, Command(2), "h1", body.Publish("x")));
    }

    [Fact]
    public async Task ACommandThatCannotTakeTheGateWithinTenSecondsTimesOut()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var held = new HeldBody();
        var first = Execute(harness, session, Command(1), "h0", held.Publish("h1"));
        await held.Entered.WaitAsync(Wait, TestContext.Current.CancellationToken);

        var second = Execute(harness, session, Command(2), "h0", new Body().Publish("h2"));
        harness.Clock.Advance(PlaytestSessionStore<FakeStoredState>.GateTimeout - TimeSpan.FromMilliseconds(1));
        Assert.False(second.IsCompleted);
        harness.Clock.Advance(TimeSpan.FromMilliseconds(1));

        var timedOut = Assert.IsType<Outcome.GateTimeout>(await second.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal("h0", timedOut.Current.StateHash);

        held.Release();
        Assert.IsType<Outcome.Applied>(await first.WaitAsync(Wait, TestContext.Current.CancellationToken));

        // The caller's own cancellation is not a timeout.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => harness.Store.ExecuteAsync(
            Alice, session, Command(3), "h1", new Body().Publish("h2"), cancelled.Token));
    }

    [Fact]
    public async Task AFailingBodyReleasesTheGate()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Execute(
            harness, session, Command(1), "h0", (_, _) => throw new InvalidOperationException("body failed")));

        Assert.IsType<Outcome.Applied>(await Execute(harness, session, Command(1), "h0", new Body().Publish("h1")));
    }

    [Fact]
    public async Task FiftyParallelCommandsFromOneViewApplyOnce()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var body = new Body(yieldFirst: true);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var commands = Enumerable.Range(1, 50)
            .Select(index => Task.Run(
                async () =>
                {
                    await go.Task;
                    return await Execute(harness, session, Command(index), "h0", body.Publish($"h0-{index}"));
                },
                TestContext.Current.CancellationToken))
            .ToArray();
        go.SetResult();
        var outcomes = await Task.WhenAll(commands).WaitAsync(Wait, TestContext.Current.CancellationToken);

        var applied = Assert.IsType<Outcome.Applied>(Assert.Single(outcomes, outcome => outcome is Outcome.Applied));
        Assert.Equal(49, outcomes.Count(outcome => outcome is Outcome.StateConflict));
        Assert.All(outcomes.OfType<Outcome.StateConflict>(), conflict => Assert.Same(applied.State, conflict.Current));
        Assert.Equal(1, body.Runs);
        Assert.Same(applied.State, harness.Store.Find(Alice, session)!.State);
    }

    /// <summary>
    /// A command holds the gate and another waits on it. The removal takes effect at once and
    /// frees the slot; both commands then answer not found, nothing is published, and no
    /// disposed gate is ever met.
    /// </summary>
    [Theory]
    [InlineData(Removal.Delete, HeldStep.Publish, "deleted")]
    [InlineData(Removal.Evict, HeldStep.Publish, "evicted")]
    [InlineData(Removal.Expire, HeldStep.Publish, "lifetime_expired")]
    [InlineData(Removal.Sweep, HeldStep.Publish, "lifetime_expired")]
    [InlineData(Removal.Delete, HeldStep.Decline, "deleted")]
    [InlineData(Removal.Evict, HeldStep.Decline, "evicted")]
    [InlineData(Removal.Expire, HeldStep.Decline, "lifetime_expired")]
    [InlineData(Removal.Sweep, HeldStep.Decline, "lifetime_expired")]
    [InlineData(Removal.Delete, HeldStep.Remove, "deleted")]
    [InlineData(Removal.Evict, HeldStep.Remove, "evicted")]
    [InlineData(Removal.Expire, HeldStep.Remove, "lifetime_expired")]
    [InlineData(Removal.Sweep, HeldStep.Remove, "lifetime_expired")]
    public async Task RemovalNeverWaitsForAHeldCommand(Removal removal, HeldStep heldStep, string reason)
    {
        // A one-minute lifetime expires the session while the queued command, which arrives
        // later, is still inside its ten-second gate wait.
        using var harness = new SessionStoreHarness(maxLifetime: TimeSpan.FromMinutes(1));
        var store = harness.Store;
        var session = harness.Open(Alice);
        var held = new HeldBody();
        var first = Execute(harness, session, Command(1), "h0", held.Step(heldStep, "h1"));
        await held.Entered.WaitAsync(Wait, TestContext.Current.CancellationToken);

        harness.Clock.Advance(TimeSpan.FromSeconds(50));
        for (var index = 0; index < 13; index++)
        {
            harness.Open(Owner(index / 3));
        }

        harness.Clock.Advance(TimeSpan.FromSeconds(5));
        var queuedBody = new Body();
        var queued = Execute(harness, session, Command(2), "h0", queuedBody.Publish("h2"));
        harness.Clock.Advance(TimeSpan.FromSeconds(1));
        harness.Open(Alice);
        harness.Open(Alice);
        Assert.Equal(16, store.LiveCount);
        Assert.IsType<CapacityReached>(store.Register(Newcomer, Deck, FakeStoredState.At("h0")));
        Assert.False(queued.IsCompleted);

        switch (removal)
        {
            case Removal.Delete:
                Assert.True(store.Remove(Alice, session));
                break;
            case Removal.Evict:
                Assert.True(Assert.IsType<Registered>(store.Register(Alice, Deck, FakeStoredState.At("h0"))).EvictedOwnSession);
                break;
            case Removal.Expire:
                harness.Clock.Advance(TimeSpan.FromSeconds(5));
                Assert.Null(store.Find(Alice, session));
                break;
            case Removal.Sweep:
                harness.Clock.Advance(TimeSpan.FromSeconds(5));
                Assert.Equal(1, store.Sweep());
                break;
        }

        // Removed at once, while the first command still holds the gate.
        Assert.False(first.IsCompleted);
        Assert.False(queued.IsCompleted);
        Assert.Null(store.Find(Alice, session));
        if (removal == Removal.Evict)
        {
            Assert.Equal(16, store.LiveCount);
        }
        else
        {
            Assert.Equal(15, store.LiveCount);
            Assert.IsType<Registered>(store.Register(Newcomer, Deck, FakeStoredState.At("h0")));
        }

        held.Release();
        Assert.IsType<Outcome.NotFound>(await first.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.IsType<Outcome.NotFound>(await queued.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal(0, queuedBody.Runs);
        Assert.Null(store.Find(Alice, session));
        Assert.Equal(reason, Field<string>(Assert.Single(harness.Events(2101)), "reason"));
    }

    [Fact]
    public async Task AGateTimeoutAfterRemovalAnswersNotFound()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        var held = new HeldBody();
        var first = Execute(harness, session, Command(1), "h0", held.Publish("h1"));
        await held.Entered.WaitAsync(Wait, TestContext.Current.CancellationToken);
        var queuedBody = new Body();
        var queued = Execute(harness, session, Command(2), "h0", queuedBody.Publish("h2"));

        Assert.True(harness.Store.Remove(Alice, session));
        harness.Clock.Advance(PlaytestSessionStore<FakeStoredState>.GateTimeout);

        Assert.IsType<Outcome.NotFound>(await queued.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.False(first.IsCompleted);
        held.Release();
        Assert.IsType<Outcome.NotFound>(await first.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal(0, queuedBody.Runs);
        Assert.Equal("deleted", Field<string>(Assert.Single(harness.Events(2101)), "reason"));
    }

    [Theory]
    [InlineData(HeldStep.Publish)]
    [InlineData(HeldStep.Decline)]
    public async Task ASessionThatExpiresWhileItsCommandRunsPublishesNothing(HeldStep heldStep)
    {
        using var harness = new SessionStoreHarness(maxLifetime: TimeSpan.FromMinutes(1));
        var session = harness.Open(Alice);
        var held = new HeldBody();
        var first = Execute(harness, session, Command(1), "h0", held.Step(heldStep, "h1"));
        await held.Entered.WaitAsync(Wait, TestContext.Current.CancellationToken);

        // Nothing looks the session up or sweeps it; the command finds it expired when it commits.
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        held.Release();

        Assert.IsType<Outcome.NotFound>(await first.WaitAsync(Wait, TestContext.Current.CancellationToken));
        Assert.Equal(0, harness.Store.LiveCount);
        var ended = Assert.Single(harness.Events(2101));
        Assert.Equal(("lifetime_expired", 0), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount")));
    }

    private static Task<Outcome> Execute(
        SessionStoreHarness harness,
        string session,
        PlaytestCommandKey command,
        string expectedStateHash,
        Func<FakeStoredState, CancellationToken, Task<Step>> body) =>
        harness.Store.ExecuteAsync(Alice, session, command, expectedStateHash, body, TestContext.Current.CancellationToken);

    /// <summary>Bodies that count their runs.</summary>
    private sealed class Body(bool yieldFirst = false)
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Func<FakeStoredState, CancellationToken, Task<Step>> Publish(string nextHash) => async (state, _) =>
        {
            Interlocked.Increment(ref _runs);
            if (yieldFirst)
            {
                await Task.Yield();
            }

            return new Step.Publish(state.Next(nextHash), $"applied {nextHash}");
        };

        public Func<FakeStoredState, CancellationToken, Task<Step>> Decline() => (_, _) =>
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult<Step>(new Step.Decline("declined"));
        };

        public Func<FakeStoredState, CancellationToken, Task<Step>> Remove(PlaytestSessionEndReason reason) => (_, _) =>
        {
            Interlocked.Increment(ref _runs);
            return Task.FromResult<Step>(new Step.Remove(reason, "removed"));
        };
    }

    /// <summary>A body that holds the gate until released.</summary>
    private sealed class HeldBody
    {
        private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Entered => _entered.Task;

        public void Release() => _release.SetResult();

        public Func<FakeStoredState, CancellationToken, Task<Step>> Step(HeldStep step, string nextHash) => async (state, _) =>
        {
            _entered.SetResult();
            await _release.Task;
            return step switch
            {
                HeldStep.Publish => new Step.Publish(state.Next(nextHash), $"applied {nextHash}"),
                HeldStep.Decline => new Step.Decline("declined"),
                _ => new Step.Remove(PlaytestSessionEndReason.Stale, "removed")
            };
        };

        public Func<FakeStoredState, CancellationToken, Task<Step>> Publish(string nextHash) => async (state, _) =>
        {
            _entered.SetResult();
            await _release.Task;
            return new Step.Publish(state.Next(nextHash), $"applied {nextHash}");
        };
    }
}
