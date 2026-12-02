using System.Buffers.Text;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Diagnostics;
using static Grimoire.Server.IntegrationTests.Playtesting.Sessions.SessionIds;
using CapacityReached = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestRegistration<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState>.CapacityReached;
using NotFound = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestCommandOutcome<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState, string>.NotFound;
using Registered = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestRegistration<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState>.Registered;
using Step = Grimoire.Server.Features.Playtesting.Internal.Sessions.PlaytestCommandStep<
    Grimoire.Server.IntegrationTests.Playtesting.Sessions.FakeStoredState, string>;

namespace Grimoire.Server.IntegrationTests.Playtesting.Sessions;

/// <summary>
/// The session store's lifecycle on a fake clock: handles, idle and absolute expiry refused
/// lazily before any sweep, the per-user and global caps, delete, owner scoping, the sweep and
/// its hosted sweeper, and the store events with their fields.
/// </summary>
public sealed class PlaytestSessionStoreLifecycleTests
{
    private const int StartedEvent = 2100;
    private const int EndedEvent = 2101;
    private const int CapacityRefusedEvent = 2102;
    private const int SweepEvent = 2103;

    [Fact]
    public void RegisterIssuesAnOpaqueHandleAndFindTouchesTheSession()
    {
        using var harness = new SessionStoreHarness();
        var state = FakeStoredState.At("h0");

        var registered = Assert.IsType<Registered>(harness.Store.Register(Alice, Deck, state));
        var other = harness.Open(Alice);

        var session = registered.Session;
        Assert.False(registered.EvictedOwnSession);
        Assert.Matches("^[A-Za-z0-9_-]{22}$", session.SessionId);
        Assert.Equal(16, Base64Url.DecodeFromChars(session.SessionId).Length);
        Assert.NotEqual(session.SessionId, other);
        Assert.Equal(
            (Alice, Deck, SessionStoreHarness.Start, SessionStoreHarness.Start),
            (session.OwnerId, session.HumanDeckId, session.CreatedAt, session.LastTouchedAt));
        Assert.Same(state, session.State);

        harness.Clock.Advance(TimeSpan.FromMinutes(5));
        var found = harness.Store.Find(Alice, session.SessionId);

        Assert.NotNull(found);
        Assert.Same(state, found.State);
        Assert.Equal(SessionStoreHarness.Start, found.CreatedAt);
        Assert.Equal(SessionStoreHarness.Start.AddMinutes(5), found.LastTouchedAt);
        Assert.Equal(2, harness.Store.LiveCount);
    }

    [Fact]
    public async Task IdleSessionsAreRefusedLazilyBeforeAnySweep()
    {
        using var harness = new SessionStoreHarness();
        var idle = harness.Options.IdleTimeout;
        var kept = harness.Open(Alice);
        var commanded = harness.Open(Alice);
        var deleted = harness.Open(Alice);

        // Each lookup touches, so a session used within the idle timeout stays live.
        harness.Clock.Advance(idle - TimeSpan.FromSeconds(1));
        Assert.NotNull(harness.Store.Find(Alice, kept));
        Assert.NotNull(harness.Store.Find(Alice, commanded));
        Assert.NotNull(harness.Store.Find(Alice, deleted));
        harness.Clock.Advance(idle - TimeSpan.FromSeconds(1));
        Assert.NotNull(harness.Store.Find(Alice, kept));
        Assert.NotNull(harness.Store.Find(Alice, commanded));
        Assert.NotNull(harness.Store.Find(Alice, deleted));

        harness.Clock.Advance(idle);
        var runs = 0;
        var outcome = await harness.Store.ExecuteAsync<string>(
            Alice,
            commanded,
            Command(1),
            "h0",
            (state, _) =>
            {
                runs++;
                return Task.FromResult<Step>(new Step.Publish(state.Next("h1"), "applied"));
            },
            TestContext.Current.CancellationToken);

        Assert.Null(harness.Store.Find(Alice, kept));
        Assert.IsType<NotFound>(outcome);
        Assert.Equal(0, runs);
        Assert.False(harness.Store.Remove(Alice, deleted));
        Assert.Equal(0, harness.Store.LiveCount);
        Assert.Empty(harness.Events(SweepEvent));

        var ended = harness.Events(EndedEvent);
        Assert.Equal(3, ended.Count);
        Assert.All(ended, entry => Assert.Equal("idle_expired", Field<string>(entry, "reason")));
        Assert.Equal((idle * 3 - TimeSpan.FromSeconds(2)).TotalSeconds, Field<double>(ended[0], "ageSeconds"));
    }

    [Fact]
    public void SessionsExpireAtTheAbsoluteLifetimeHoweverRecentlyUsed()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);

        for (var hour = 1; hour < 12; hour++)
        {
            harness.Clock.Advance(TimeSpan.FromHours(1));
            Assert.NotNull(harness.Store.Find(Alice, session));
        }

        harness.Clock.Advance(TimeSpan.FromMinutes(59));
        Assert.NotNull(harness.Store.Find(Alice, session));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Null(harness.Store.Find(Alice, session));
        Assert.Equal(0, harness.Store.LiveCount);
        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal("lifetime_expired", Field<string>(ended, "reason"));
        Assert.Equal(TimeSpan.FromHours(12).TotalSeconds, Field<double>(ended, "ageSeconds"));
    }

    [Fact]
    public void AStartAtThePerUserCapEvictsThatUsersLeastRecentlyTouchedSession()
    {
        using var harness = new SessionStoreHarness();
        var bobs = harness.Open(Bob);
        var first = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        var third = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(harness.Store.Find(Alice, first));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));

        var fourth = Assert.IsType<Registered>(harness.Store.Register(Alice, Deck, FakeStoredState.At("h0")));

        Assert.True(fourth.EvictedOwnSession);
        Assert.Null(harness.Store.Find(Alice, second));
        Assert.NotNull(harness.Store.Find(Alice, first));
        Assert.NotNull(harness.Store.Find(Alice, third));
        Assert.NotNull(harness.Store.Find(Bob, bobs));
        Assert.Equal(4, harness.Store.LiveCount);

        // The lookups above touched first and third together; touching first again leaves third oldest.
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.NotNull(harness.Store.Find(Alice, first));
        Assert.NotNull(harness.Store.Find(Alice, fourth.Session.SessionId));
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        harness.Open(Alice);
        Assert.Null(harness.Store.Find(Alice, third));
        Assert.NotNull(harness.Store.Find(Alice, first));

        var ended = harness.Events(EndedEvent);
        Assert.Equal(["evicted", "evicted"], ended.Select(entry => Field<string>(entry, "reason")));
        Assert.Equal(3, Field<int>(ended[0], "liveCount"));
        var started = harness.Events(StartedEvent)[4];
        Assert.Equal(
            (4, 3, true),
            (Field<int>(started, "liveCount"), Field<int>(started, "userLiveCount"), Field<bool>(started, "evicted")));
    }

    [Fact]
    public void TheGlobalCapRefusesAUserUnderTheirCapWithoutEvictingAnotherUser()
    {
        using var harness = new SessionStoreHarness();
        var handles = new List<(Guid Owner, string Session)>();
        for (var index = 0; index < 16; index++)
        {
            var owner = Owner(index / 3);
            handles.Add((owner, harness.Open(owner)));
        }

        var refused = Assert.IsType<CapacityReached>(harness.Store.Register(Newcomer, Deck, FakeStoredState.At("h0")));
        var underOwnCap = Assert.IsType<CapacityReached>(harness.Store.Register(Owner(5), Deck, FakeStoredState.At("h0")));

        Assert.Equal(TimeSpan.FromSeconds(60), refused.RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(60), underOwnCap.RetryAfter);
        Assert.Equal(16, harness.Store.LiveCount);
        Assert.All(handles, handle => Assert.NotNull(harness.Store.Find(handle.Owner, handle.Session)));
        Assert.Empty(harness.Events(EndedEvent));
        var capacity = harness.Events(CapacityRefusedEvent);
        Assert.Equal(2, capacity.Count);
        Assert.Equal((16, 16), (Field<int>(capacity[0], "liveCount"), Field<int>(capacity[0], "globalCap")));

        // An owner at their own cap still starts, by evicting only their own session.
        var atOwnCap = Assert.IsType<Registered>(harness.Store.Register(Owner(0), Deck, FakeStoredState.At("h0")));
        Assert.True(atOwnCap.EvictedOwnSession);
        Assert.Equal(16, harness.Store.LiveCount);
        Assert.All(handles.Skip(3), handle => Assert.NotNull(harness.Store.Find(handle.Owner, handle.Session)));
        Assert.Single(handles.Take(3), handle => harness.Store.Find(handle.Owner, handle.Session) is null);
        Assert.Equal("evicted", Field<string>(Assert.Single(harness.Events(EndedEvent)), "reason"));
    }

    [Fact]
    public void DeleteRemovesOnlyTheOwnersLiveSession()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);

        Assert.False(harness.Store.Remove(Bob, session));
        Assert.NotNull(harness.Store.Find(Alice, session));
        Assert.False(harness.Store.Remove(Alice, Unknown));
        Assert.False(harness.Store.Remove(Alice, "not-a-handle"));
        Assert.False(harness.Store.Remove(Alice, string.Empty));

        harness.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.True(harness.Store.Remove(Alice, session));

        Assert.Null(harness.Store.Find(Alice, session));
        Assert.False(harness.Store.Remove(Alice, session));
        Assert.Equal(0, harness.Store.LiveCount);
        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal(("deleted", 0, 180d), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount"), Field<double>(ended, "ageSeconds")));
    }

    [Fact]
    public async Task AForeignSessionAnswersExactlyLikeAnUnknownOneAndIsNeverTouched()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        harness.Clock.Advance(harness.Options.IdleTimeout - TimeSpan.FromMinutes(1));

        var runs = 0;
        Func<FakeStoredState, CancellationToken, Task<Step>> body = (state, _) =>
        {
            runs++;
            return Task.FromResult<Step>(new Step.Publish(state.Next("h1"), "applied"));
        };

        foreach (var (owner, handle) in new[] { (Bob, session), (Alice, Unknown), (Alice, "not-a-handle"), (Alice, string.Empty) })
        {
            Assert.Null(harness.Store.Find(owner, handle));
            Assert.False(harness.Store.Remove(owner, handle));
            Assert.IsType<NotFound>(await harness.Store.ExecuteAsync<string>(
                owner, handle, Command(1), "h0", body, TestContext.Current.CancellationToken));
        }

        Assert.Equal(0, runs);

        // The foreign lookups did not touch it: it still idles out on the owner's last touch.
        harness.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Null(harness.Store.Find(Alice, session));
        Assert.Equal("idle_expired", Field<string>(Assert.Single(harness.Events(EndedEvent)), "reason"));
    }

    [Fact]
    public void SweepRemovesOnlyExpiredSessions()
    {
        using var harness = new SessionStoreHarness();
        var expiring = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromHours(1));
        var fresh = harness.Open(Bob);
        harness.Clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal(2, harness.Store.LiveCount);
        Assert.Equal(1, harness.Store.Sweep());
        Assert.Equal(0, harness.Store.Sweep());

        Assert.Equal(1, harness.Store.LiveCount);
        Assert.NotNull(harness.Store.Find(Bob, fresh));
        Assert.Null(harness.Store.Find(Alice, expiring));
        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal(("idle_expired", 1), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount")));
        var sweeps = harness.Events(SweepEvent);
        Assert.Equal(2, sweeps.Count);
        Assert.Equal((1, 1), (Field<int>(sweeps[0], "removedCount"), Field<int>(sweeps[0], "liveCount")));
        Assert.Equal((0, 1), (Field<int>(sweeps[1], "removedCount"), Field<int>(sweeps[1], "liveCount")));
        Field<double>(sweeps[0], "elapsedMs");
    }

    [Fact]
    public async Task TheSweeperSweepsEveryMinuteOnTheStoreClock()
    {
        using var harness = new SessionStoreHarness();
        var expiring = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromHours(1));
        var fresh = harness.Open(Bob);
        harness.Clock.Advance(TimeSpan.FromHours(1));

        // Expired but not yet looked up or swept: still held.
        Assert.Equal(2, harness.Store.LiveCount);
        Assert.Equal(TimeSpan.FromMinutes(1), PlaytestSessionSweeper.Interval);

        // Advance only once the sweeper's timer is armed, and only by one interval; then wait
        // in real time without moving the clock again.
        var clock = new TimerArmedClock(harness.Clock);
        using var sweeper = new PlaytestSessionSweeper(harness.SweepTargets, clock);
        await sweeper.StartAsync(TestContext.Current.CancellationToken);
        await clock.Armed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        harness.Clock.Advance(PlaytestSessionSweeper.Interval);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (harness.Events(SweepEvent).Count == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await sweeper.StopAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(harness.Events(SweepEvent));
        Assert.Equal(1, harness.Store.LiveCount);
        Assert.NotNull(harness.Store.Find(Bob, fresh));
        Assert.Equal("idle_expired", Field<string>(Assert.Single(harness.Events(EndedEvent)), "reason"));
        Assert.Null(harness.Store.Find(Alice, expiring));
    }

    [Fact]
    public void StoreEventsCarryTheirFieldsAndNoIdentifiers()
    {
        using var harness = new SessionStoreHarness();
        var session = harness.Open(Alice);
        Assert.True(harness.Store.Remove(Alice, session));
        harness.Store.Sweep();

        var started = Assert.Single(harness.Events(StartedEvent));
        Assert.Equal("PlaytestSessionStarted", started.EventId.Name);
        Assert.Equal(
            ("playtest_start", "started", 1, 1, false),
            (Field<string>(started, "route"), Field<string>(started, "outcome"), Field<int>(started, "liveCount"),
                Field<int>(started, "userLiveCount"), Field<bool>(started, "evicted")));
        Assert.Equal(
            ("playtester-ai-policy-v2", FakeStoredState.SampleCapabilityVersion, FakeStoredState.FingerprintPrefix),
            (Field<string>(started, "aiPolicyVersion"), Field<string>(started, "capabilityVersion"),
                Field<string>(started, "fingerprint")));
        Field<double>(started, "elapsedMs");

        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal(
            ("playtest_session", "ended", "deleted", FakeStoredState.FingerprintPrefix),
            (Field<string>(ended, "route"), Field<string>(ended, "outcome"), Field<string>(ended, "reason"),
                Field<string>(ended, "fingerprint")));

        var sentinels = new[] { session, Alice.ToString(), Deck.ToString(), FakeStoredState.Fingerprint, "h0" };
        Assert.All(harness.Logs.Entries, entry =>
            Assert.DoesNotContain(sentinels, sentinel => entry.SearchableText.Contains(sentinel, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void ExpiredUnsweptSessionsHoldNoGlobalCapSlot()
    {
        using var harness = new SessionStoreHarness();
        var expiring = harness.Open(Owner(5));
        harness.Clock.Advance(TimeSpan.FromHours(1));
        for (var index = 0; index < 15; index++)
        {
            harness.Open(Owner(index / 3));
        }

        harness.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(16, harness.Store.LiveCount);

        var registered = Assert.IsType<Registered>(harness.Store.Register(Newcomer, Deck, FakeStoredState.At("h0")));

        Assert.False(registered.EvictedOwnSession);
        Assert.Equal(16, harness.Store.LiveCount);
        Assert.Null(harness.Store.Find(Owner(5), expiring));
        Assert.Empty(harness.Events(CapacityRefusedEvent));
        Assert.Empty(harness.Events(SweepEvent));
        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal(("idle_expired", 15), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount")));
    }

    [Fact]
    public void ExpiredUnsweptSessionsHoldNoPerUserCapSlot()
    {
        using var harness = new SessionStoreHarness();
        var expiring = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromHours(1));
        var second = harness.Open(Alice);
        var third = harness.Open(Alice);
        harness.Clock.Advance(TimeSpan.FromHours(1));

        var registered = Assert.IsType<Registered>(harness.Store.Register(Alice, Deck, FakeStoredState.At("h0")));

        Assert.False(registered.EvictedOwnSession);
        Assert.Equal(3, harness.Store.LiveCount);
        Assert.NotNull(harness.Store.Find(Alice, second));
        Assert.NotNull(harness.Store.Find(Alice, third));
        Assert.Null(harness.Store.Find(Alice, expiring));
        var ended = Assert.Single(harness.Events(EndedEvent));
        Assert.Equal(("idle_expired", 2), (Field<string>(ended, "reason"), Field<int>(ended, "liveCount")));
        var started = harness.Events(StartedEvent)[3];
        Assert.Equal((3, false), (Field<int>(started, "userLiveCount"), Field<bool>(started, "evicted")));
    }

    internal static T Field<T>(CapturedLogEntry entry, string name) =>
        Assert.IsType<T>(entry.Properties.TryGetValue(name, out var value) ? value : throw new KeyNotFoundException(name));
}
