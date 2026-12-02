using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Grimoire.Server.IntegrationTests.Playtesting.Sessions;

/// <summary>An opaque state for the store: a hash and a turn counter, nothing of a game.</summary>
internal sealed record FakeStoredState(string StateHash, int Turn) : IPlaytestStoredState
{
    public const string Fingerprint = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    public const string FingerprintPrefix = "0123456789ab";

    public string SessionFingerprint => Fingerprint;

    public string AiPolicyVersion => "playtester-ai-policy-v2";

    /// <summary>A well-formed capability bundle version: <c>capabilities-</c> and 64 lowercase hex digits.</summary>
    public const string SampleCapabilityVersion = "capabilities-a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

    public string CapabilityVersion => SampleCapabilityVersion;

    public static FakeStoredState At(string hash) => new(hash, 0);

    public FakeStoredState Next(string hash) => new(hash, Turn + 1);
}

/// <summary>A store on a fake clock with its events captured.</summary>
internal sealed class SessionStoreHarness : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly ILoggerFactory _loggers;

    public SessionStoreHarness(TimeSpan? idleTimeout = null, TimeSpan? maxLifetime = null)
    {
        var options = new PlaytestSessionOptions();
        options.IdleTimeout = idleTimeout ?? options.IdleTimeout;
        options.MaxLifetime = maxLifetime ?? options.MaxLifetime;
        Options = options;

        _loggers = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
        Store = new PlaytestSessionStore<FakeStoredState>(
            Microsoft.Extensions.Options.Options.Create(options),
            Clock,
            _loggers.CreateLogger<PlaytestSessionStore<FakeStoredState>>(),
            SweepTargets);
    }

    public FakeTimeProvider Clock { get; } = new(Start);

    public TestLogCollectorProvider Logs { get; } = new();

    public PlaytestSessionOptions Options { get; }

    public PlaytestSessionSweepTargets SweepTargets { get; } = new();

    public PlaytestSessionStore<FakeStoredState> Store { get; }

    public IReadOnlyList<CapturedLogEntry> Events(int eventId) =>
        [.. Logs.Entries.Where(entry => entry.EventId.Id == eventId)];

    /// <summary>Registers a session that must be accepted and returns its handle.</summary>
    public string Open(Guid owner, string hash = "h0") =>
        Assert.IsType<PlaytestRegistration<FakeStoredState>.Registered>(
            Store.Register(owner, SessionIds.Deck, FakeStoredState.At(hash))).Session.SessionId;

    public void Dispose() => _loggers.Dispose();
}

/// <summary>Fixed owners and the deck the sessions play.</summary>
internal static class SessionIds
{
    public static readonly Guid Alice = Guid.Parse("a11ce000-0000-4000-8000-000000000001");
    public static readonly Guid Bob = Guid.Parse("b0b00000-0000-4000-8000-000000000002");
    public static readonly Guid Newcomer = Guid.Parse("c0c00000-0000-4000-8000-000000000003");
    public static readonly Guid Deck = Guid.Parse("d3c40000-0000-4000-8000-000000000004");

    /// <summary>A well-formed handle the store never issued.</summary>
    public const string Unknown = "AAAAAAAAAAAAAAAAAAAAAA";

    public static Guid Owner(int index) => new($"0000{index:D4}-0000-4000-8000-000000000000");

    public static PlaytestCommandKey Command(int index, string digest = "digest") =>
        new(new Guid($"c0ffee00-0000-4000-8000-{index:D12}"), digest);
}

/// <summary>A view of a fake clock that reports when a timer is first created on it.</summary>
internal sealed class TimerArmedClock(FakeTimeProvider inner) : TimeProvider
{
    private readonly TaskCompletionSource _armed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Armed => _armed.Task;

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override long GetTimestamp() => inner.GetTimestamp();

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = inner.CreateTimer(callback, state, dueTime, period);
        _armed.TrySetResult();
        return timer;
    }
}
