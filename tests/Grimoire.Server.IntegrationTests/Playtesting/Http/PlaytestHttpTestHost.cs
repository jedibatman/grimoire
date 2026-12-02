using System.Collections.Concurrent;
using System.Collections.Immutable;
using Grimoire.Server.Features.Accounts.Internal.Provider;
using Grimoire.Server.Features.Accounts.Internal.Sessions;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Adapter;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Http;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Accounts;
using Grimoire.Server.IntegrationTests.Catalog;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Playtesting.Game;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Playtesting.Http;

/// <summary>
/// A host for <c>/app-api/playtests/**</c> with no database: the real pipeline (identity gate,
/// authentication, the session policy, request protection, Problem Details), the real transport,
/// session port, and opponent policy, and a real session store on a fake clock. Readiness, the
/// freshness check, and the rules shape probe are scripted doubles: readiness applies the real
/// request checks and builds its tables from the curated walk fixtures, so the games are real.
/// Two signed-in users share the host.
/// </summary>
internal sealed class PlaytestHttpTestHost : IDisposable
{
    public static readonly Guid OwnerId = Guid.Parse("41000000-0000-0000-0000-0000000000e1");
    public static readonly Guid OtherUserId = Guid.Parse("41000000-0000-0000-0000-0000000000e2");

    /// <summary>An owned deck in another format.</summary>
    public static readonly Guid NonCommanderDeckId = Guid.Parse("42000000-0000-4000-8000-000000000005");

    /// <summary>A Commander deck the other user owns.</summary>
    public static readonly Guid ForeignDeckId = Guid.Parse("42000000-0000-4000-8000-000000000006");

    public static readonly DateTimeOffset Start = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private const string ApplicationCategory = "Grimoire";

    private PlaytestHttpTestHost(
        GrimoireWebApplicationFactory factory,
        ScriptedPlaytestReadiness readiness,
        ScriptedPlaytestFreshness freshness,
        ScriptedPlaytestingAvailability availability,
        FakeTimeProvider clock,
        CountingTimerClock storeClock,
        IReadOnlyDictionary<Guid, string> cookies)
    {
        Factory = factory;
        Readiness = readiness;
        Freshness = freshness;
        Availability = availability;
        Clock = clock;
        StoreClock = storeClock;
        Cookies = cookies;
    }

    public GrimoireWebApplicationFactory Factory { get; }

    public ScriptedPlaytestReadiness Readiness { get; }

    public ScriptedPlaytestFreshness Freshness { get; }

    public ScriptedPlaytestingAvailability Availability { get; }

    /// <summary>The store's clock; only the store reads it, so expiry moves only when a test advances it.</summary>
    public FakeTimeProvider Clock { get; }

    /// <summary>The store's view of <see cref="Clock"/>, counting the gate timers it arms.</summary>
    public CountingTimerClock StoreClock { get; }

    public IPlaytestSessionStore<PlaytestSessionState> Store =>
        Factory.Services.GetRequiredService<IPlaytestSessionStore<PlaytestSessionState>>();

    public IPlaytestSession Session => Factory.Services.GetRequiredService<IPlaytestSession>();

    private IReadOnlyDictionary<Guid, string> Cookies { get; }

    /// <param name="logs">An optional log capture of the application categories, down to <paramref name="applicationLevel"/>.</param>
    /// <param name="applicationLevel">The lowest level captured from <c>Grimoire</c> categories.</param>
    /// <param name="services">Further test registrations, applied last, such as a substitute opponent policy.</param>
    public static PlaytestHttpTestHost Create(
        TestLogCollectorProvider? logs = null,
        LogLevel applicationLevel = LogLevel.Information,
        Action<IServiceCollection>? services = null)
    {
        var readiness = new ScriptedPlaytestReadiness();
        var freshness = new ScriptedPlaytestFreshness();
        var availability = new ScriptedPlaytestingAvailability();
        var clock = new FakeTimeProvider(Start);
        var storeClock = new CountingTimerClock(clock);
        var cookies = new Dictionary<Guid, string>();
        var factory = GrimoireWebApplicationFactory.Unreachable(configure: builder =>
        {
            builder.UseEnvironment(Environments.Development);
            if (logs is not null)
            {
                builder.ConfigureLogging(logging =>
                {
                    logging.AddProvider(logs);
                    logging.AddFilter<TestLogCollectorProvider>(ApplicationCategory, applicationLevel);
                });
            }

            builder.ConfigureTestServices(collection =>
            {
                collection.AddSingleton<IPlaytestReadiness>(readiness);
                collection.AddSingleton<IPlaytestDeckFreshness>(freshness);
                collection.AddSingleton<IPlaytestingAvailabilityProbe>(availability);

                // A closed registration wins over the open generic one, so the transport gets this store.
                collection.AddSingleton<IPlaytestSessionStore<PlaytestSessionState>>(provider =>
                    new PlaytestSessionStore<PlaytestSessionState>(
                        Microsoft.Extensions.Options.Options.Create(new PlaytestSessionOptions()),
                        storeClock,
                        provider.GetRequiredService<ILogger<PlaytestSessionStore<PlaytestSessionState>>>(),
                        provider.GetRequiredService<PlaytestSessionSweepTargets>()));

                collection.Configure<AuthenticationOptions>(options =>
                    options.SchemeMap[ProviderDefaults.ValidationScheme].HandlerType = typeof(TestBearerHandler));

                var store = new InMemoryBrowserSessionStore();
                var protection = AccountTestHosts.AddInMemorySessions(collection, store);
                foreach (var (userId, email) in new[] { (OwnerId, "owner@example.test"), (OtherUserId, "other@example.test") })
                {
                    store.Add(userId, email, out var key);
                    cookies[userId] = WebEncoders.Base64UrlEncode(
                        protection.CreateProtector(AccountSessionDefaults.ProtectorPurpose).Protect(key));
                }

                services?.Invoke(collection);
            });
        });

        _ = factory.Services;
        return new PlaytestHttpTestHost(factory, readiness, freshness, availability, clock, storeClock, cookies);
    }

    public HttpClient CreateClient() => Factory.CreateRawClient();

    /// <summary>A browser signed in as <paramref name="userId"/>, with its antiforgery token and expected user.</summary>
    public async Task<AccountBrowser> CreateBrowserAsync(HttpClient client, Guid userId)
    {
        var browser = new AccountBrowser(client);
        browser.Cookies[AccountTestHosts.SessionCookie] = Cookies[userId];
        await browser.FetchAntiforgeryAsync(TestContext.Current.CancellationToken);
        browser.ExpectedUser = userId;
        return browser;
    }

    /// <summary>A browser signed in as <see cref="OwnerId"/>.</summary>
    public Task<AccountBrowser> CreateBrowserAsync(HttpClient client) => CreateBrowserAsync(client, OwnerId);

    /// <summary>The live session behind a handle, read past the transport.</summary>
    public PlaytestSessionState State(string sessionId, Guid? owner = null) =>
        Assert.IsType<PlaytestSessionSnapshot<PlaytestSessionState>>(Store.Find(owner ?? OwnerId, sessionId)).State;

    /// <summary>The playtest endpoints from the application's route table.</summary>
    public IReadOnlyList<RouteEndpoint> Endpoints() =>
        [.. Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(static endpoint => endpoint.RoutePattern.RawText?.StartsWith(PlaytestEndpoints.Prefix, StringComparison.Ordinal) == true)];

    public void Dispose() => Factory.Dispose();
}

/// <summary>One deck the scripted readiness knows.</summary>
/// <param name="Owner">Its owner.</param>
/// <param name="Id">The deck.</param>
/// <param name="Name">The deck name.</param>
/// <param name="Format">The format token.</param>
/// <param name="Fixture">The curated walk deck whose commander and cards it plays.</param>
internal sealed record ScriptedDeck(Guid Owner, Guid Id, string Name, string Format, FixtureDeck Fixture);

/// <summary>
/// Readiness over an in-memory deck map. The four checks that need no deck read are the real
/// <see cref="PlaytestRequestChecks"/>; an unknown or foreign opponent and a non-Commander one
/// follow in that order. A prepared table is the walk fixtures' table with the requested decks'
/// identifiers and names, seeded with the transport's seed unless a test pins one.
/// </summary>
internal sealed class ScriptedPlaytestReadiness : IPlaytestReadiness
{
    private readonly ConcurrentDictionary<Guid, ScriptedDeck> _decks = new();
    private readonly ConcurrentQueue<string> _seeds = new();
    private int _prepares;
    private int _setups;

    public ScriptedPlaytestReadiness()
    {
        var fixtures = PlaytestGameFixtures.Decks;
        for (var index = 0; index < 4; index++)
        {
            Add(new ScriptedDeck(PlaytestHttpTestHost.OwnerId, fixtures[index].Id, fixtures[index].Name, "commander", fixtures[index]));
        }

        Add(new ScriptedDeck(PlaytestHttpTestHost.OwnerId, PlaytestHttpTestHost.NonCommanderDeckId, "Standard Brew", "standard", fixtures[0]));
        Add(new ScriptedDeck(PlaytestHttpTestHost.OtherUserId, PlaytestHttpTestHost.ForeignDeckId, "Their Deck", "commander", fixtures[1]));
    }

    /// <summary>The owner's four Commander fixture decks, the human deck first.</summary>
    public static ImmutableArray<Guid> TableDecks => [.. PlaytestGameFixtures.Decks.Take(4).Select(static deck => deck.Id)];

    public static Guid HumanDeck => TableDecks[0];

    public static ImmutableArray<Guid> Opponents => TableDecks[1..];

    /// <summary>When set, every prepared table is blocked by one table blocker.</summary>
    public bool Blocked { get; set; }

    /// <summary>When set, every prepared table uses this seed instead of the transport's.</summary>
    public string? PinnedSeed { get; set; }

    /// <summary>When set, every call answers it.</summary>
    public PlaytestPreparation? PreparationOverride { get; set; }

    public DecksState? DecksUnavailable { get; set; }

    /// <summary>Library overrides by deck, so two tables can differ only in hidden cards.</summary>
    public ConcurrentDictionary<Guid, ImmutableArray<FixtureDeckEntry>> Libraries { get; } = new();

    public int Prepares => Volatile.Read(ref _prepares);

    public int Setups => Volatile.Read(ref _setups);

    /// <summary>The seeds the transport passed, in call order.</summary>
    public IReadOnlyList<string> Seeds => [.. _seeds];

    /// <summary>The seeds every table was actually built with, for log scans.</summary>
    public ConcurrentBag<string> UsedSeeds { get; } = [];

    public void Add(ScriptedDeck deck) => _decks[deck.Id] = deck;

    public Task<PlaytestSetupRead> ReadSetupAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _setups);
        if (DecksUnavailable is { } state)
        {
            return Task.FromResult<PlaytestSetupRead>(new PlaytestSetupRead.DecksUnavailable(state));
        }

        if (Owned(ownerId, deckId) is not { } deck)
        {
            return Task.FromResult<PlaytestSetupRead>(new PlaytestSetupRead.DeckNotFound());
        }

        ImmutableArray<DeckSummary> candidates =
        [
            .. _decks.Values
                .Where(other => other.Owner == ownerId && other.Id != deckId && IsCommander(other))
                .OrderBy(static other => other.Name, StringComparer.Ordinal)
                .Select(Summary),
        ];
        return Task.FromResult<PlaytestSetupRead>(
            new PlaytestSetupRead.Available(new PlaytestSetup(Summary(deck), IsCommander(deck), candidates)));
    }

    public Task<PlaytestPreparation> PrepareAsync(
        Guid ownerId,
        PlaytestTableRequest request,
        string seed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Interlocked.Increment(ref _prepares);
        _seeds.Enqueue(seed);
        return Task.FromResult(Prepare(ownerId, request, PinnedSeed ?? seed));
    }

    private PlaytestPreparation Prepare(Guid ownerId, PlaytestTableRequest request, string seed)
    {
        if (PreparationOverride is { } answer)
        {
            return answer;
        }

        if (DecksUnavailable is { } state)
        {
            return new PlaytestPreparation.DecksUnavailable(state);
        }

        if (Owned(ownerId, request.HumanDeckId) is not { } human)
        {
            return new PlaytestPreparation.DeckNotFound();
        }

        if (PlaytestRequestChecks.Check(request.HumanDeckId, request.OpponentDeckIds, out var opponentIds) is { } refusal)
        {
            return refusal;
        }

        var opponents = opponentIds.Select(id => Owned(ownerId, id)).ToImmutableArray();
        if (opponents.Any(static deck => deck is null))
        {
            return PlaytestRequestChecks.Reject(PlaytestRequestRejections.OpponentUnavailable);
        }

        if (!opponents.All(static deck => IsCommander(deck!)))
        {
            return PlaytestRequestChecks.Reject(PlaytestRequestRejections.OpponentNotCommander);
        }

        ImmutableArray<ScriptedDeck> seats = [human, .. opponents.Select(static deck => deck!)];
        var table = PlaytestGameFixtures.Table(seed, [.. seats.Select(SeatDeck)]);
        UsedSeeds.Add(seed);
        return new PlaytestPreparation.Prepared(Report(table, seats), table);
    }

    private FixtureDeck SeatDeck(ScriptedDeck deck) =>
        deck.Fixture with
        {
            Id = deck.Id,
            Name = deck.Name,
            Cards = Libraries.TryGetValue(deck.Id, out var library) ? library : deck.Fixture.Cards,
        };

    private PlaytestReadinessReport Report(PlaytestTable table, ImmutableArray<ScriptedDeck> seats)
    {
        ImmutableArray<PlaytestReadinessBlocker> blockers = Blocked
            ? [new PlaytestReadinessBlocker(PlaytestBlockerScopes.Table, null, null, "ruleset_missing", "Load a ruleset.", 1, Grimoire.GameRules.Canonical.RulesValue.EmptyMap)]
            : [];
        ImmutableArray<PlaytestDeckReadiness> decks =
        [
            .. table.Assignments.Select((assignment, index) => new PlaytestDeckReadiness(
                seats[index].Id,
                seats[index].Name,
                seats[index].Format,
                assignment.PlayerId,
                assignment.Controller,
                true,
                DeckCommanderValidationStatus.Valid,
                [])),
        ];
        return new PlaytestReadinessReport(
            !Blocked,
            blockers,
            decks,
            new PlaytestReadinessFacts(
                table.SessionFingerprint,
                table.Bundle.Digest(),
                "completed",
                "fixture-rules-v1",
                null,
                null,
                0,
                true,
                table.Bundle.Capabilities!.Version,
                0));
    }

    private ScriptedDeck? Owned(Guid ownerId, Guid deckId) =>
        _decks.TryGetValue(deckId, out var deck) && deck.Owner == ownerId ? deck : null;

    private static bool IsCommander(ScriptedDeck deck) => deck.Format == "commander";

    private static DeckSummary Summary(ScriptedDeck deck) =>
        new(deck.Id, deck.Name, deck.Format, PlaytestHttpTestHost.Start, PlaytestHttpTestHost.Start);
}

/// <summary>
/// The pre-action freshness check, scripted: it answers <see cref="Answer"/>, counts its calls,
/// and, while <see cref="Hold"/> is armed, signals <see cref="Entered"/> and waits for a release.
/// </summary>
internal sealed class ScriptedPlaytestFreshness : IPlaytestDeckFreshness
{
    private int _calls;

    public Func<PlaytestFreshness> Answer { get; set; } = static () => new PlaytestFreshness.Fresh();

    public int Calls => Volatile.Read(ref _calls);

    /// <summary>While set, the next call signals <see cref="Entered"/> and waits for this to complete.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public TaskCompletionSource Entered { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async Task<PlaytestFreshness> CheckAsync(Guid ownerId, PlaytestTable table, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        if (Hold is { } hold)
        {
            Hold = null;
            Entered.TrySetResult();
            await hold.Task.WaitAsync(cancellationToken);
            Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        return Answer();
    }
}

/// <summary>The rules shape probe, scripted.</summary>
internal sealed class ScriptedPlaytestingAvailability : IPlaytestingAvailabilityProbe
{
    private int _calls;

    public PlaytestingState Rules { get; set; } = PlaytestingState.Available;

    public int Calls => Volatile.Read(ref _calls);

    public Task<PlaytestingAvailability> ProbeAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult(new PlaytestingAvailability(Rules, PlaytestingState.Available, PlaytestingState.Available));
    }
}

/// <summary>A view of a fake clock that counts the timers created on it, so a test can wait for a gate waiter.</summary>
internal sealed class CountingTimerClock(FakeTimeProvider inner) : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<(int Count, TaskCompletionSource Signal)> _waiters = [];
    private int _timers;

    public int Timers => Volatile.Read(ref _timers);

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override long GetTimestamp() => inner.GetTimestamp();

    public override long TimestampFrequency => inner.TimestampFrequency;

    /// <summary>Completes once at least <paramref name="count"/> timers exist.</summary>
    public Task WhenTimers(int count)
    {
        lock (_lock)
        {
            if (_timers >= count)
            {
                return Task.CompletedTask;
            }

            var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Add((count, signal));
            return signal.Task;
        }
    }

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = inner.CreateTimer(callback, state, dueTime, period);
        lock (_lock)
        {
            _timers++;
            foreach (var waiter in _waiters.Where(waiter => waiter.Count <= _timers).ToArray())
            {
                waiter.Signal.TrySetResult();
                _waiters.Remove(waiter);
            }
        }

        return timer;
    }
}
