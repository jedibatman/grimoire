using System.Diagnostics.CodeAnalysis;

namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>
/// One live session in the store. The published state is swapped as one volatile reference,
/// so readers never take the gate and never see a half-applied command. The gate is never
/// disposed: a command still waiting on a removed entry acquires it, finds the entry ended,
/// and answers not found instead of meeting a disposed semaphore.
/// </summary>
[SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "The gate is never disposed, so a waiter on a removed entry never sees ObjectDisposedException.")]
internal sealed class PlaytestSessionEntry<TState>
    where TState : class, IPlaytestStoredState
{
    private TState _state;
    private long _lastTouchedTicks;
    private volatile bool _ended;

    public PlaytestSessionEntry(string sessionId, Guid ownerId, Guid humanDeckId, TState state, DateTimeOffset createdAt)
    {
        SessionId = sessionId;
        OwnerId = ownerId;
        HumanDeckId = humanDeckId;
        _state = state;
        CreatedAt = createdAt;
        _lastTouchedTicks = createdAt.UtcTicks;
    }

    public string SessionId { get; }

    public Guid OwnerId { get; }

    public Guid HumanDeckId { get; }

    public DateTimeOffset CreatedAt { get; }

    /// <summary>Serializes the session's commands; one holder at a time.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    /// <summary>The applied commands; read and written only under <see cref="Gate"/>.</summary>
    public PlaytestCommandLedger Ledger { get; } = new();

    public TState State => Volatile.Read(ref _state);

    public DateTimeOffset LastTouchedAt => new(Interlocked.Read(ref _lastTouchedTicks), TimeSpan.Zero);

    /// <summary>True once the entry left the store; it never becomes live again.</summary>
    public bool Ended => _ended;

    /// <summary>Moves the last touch forward to <paramref name="now"/>; a later touch is never undone.</summary>
    public void Touch(DateTimeOffset now)
    {
        var ticks = now.UtcTicks;
        var current = Interlocked.Read(ref _lastTouchedTicks);
        while (ticks > current)
        {
            var seen = Interlocked.CompareExchange(ref _lastTouchedTicks, ticks, current);
            if (seen == current)
            {
                return;
            }

            current = seen;
        }
    }

    public void Publish(TState next) => Volatile.Write(ref _state, next);

    public void MarkEnded() => _ended = true;

    public PlaytestSessionSnapshot<TState> Snapshot() =>
        new(SessionId, OwnerId, HumanDeckId, State, CreatedAt, LastTouchedAt);
}

/// <summary>
/// The idempotency ledger: the last <see cref="Capacity"/> applied commands with their request
/// digests, oldest evicted first. Only applied commands enter it, so a retried rejection is
/// evaluated again. Not thread-safe; the session gate serializes every use.
/// </summary>
internal sealed class PlaytestCommandLedger
{
    public const int Capacity = 16;

    private readonly Dictionary<Guid, string> _digests = [];
    private readonly Queue<Guid> _order = new();

    public bool TryGetDigest(Guid commandId, [NotNullWhen(true)] out string? digest) =>
        _digests.TryGetValue(commandId, out digest);

    public void Record(Guid commandId, string digest)
    {
        if (!_digests.TryAdd(commandId, digest))
        {
            return;
        }

        _order.Enqueue(commandId);
        while (_order.Count > Capacity)
        {
            _digests.Remove(_order.Dequeue());
        }
    }
}
