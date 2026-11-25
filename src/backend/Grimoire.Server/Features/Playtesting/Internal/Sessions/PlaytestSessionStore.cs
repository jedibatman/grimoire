using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Options;

namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>
/// The in-process session store of the one <c>web</c> process. Sessions live in a concurrent
/// dictionary keyed by handle. Registration and every removal (delete, eviction, expiry, the
/// sweep, and a command body's removal) take one short store-wide lock and never a session's
/// gate, so a removal frees its cap slot at once even while a command holds the gate; that
/// command finds the entry ended when it would publish and answers not found.
/// </summary>
internal sealed class PlaytestSessionStore<TState> : IPlaytestSessionStore<TState>, IPlaytestSessionSweepTarget
    where TState : class, IPlaytestStoredState
{
    /// <summary>Live sessions one owner may hold; a further start evicts their least recently touched.</summary>
    public const int PerUserCap = 3;

    /// <summary>Live sessions in all; a start by an owner under their own cap is then refused.</summary>
    public const int GlobalCap = 16;

    private const int SessionIdBytes = 16;

    /// <summary>How long a command waits for the session's gate.</summary>
    public static readonly TimeSpan GateTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The wait a refusal at the global cap advises.</summary>
    public static readonly TimeSpan CapacityRetryAfter = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, PlaytestSessionEntry<TState>> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _membership = new();
    private readonly TimeSpan _idleTimeout;
    private readonly TimeSpan _maxLifetime;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    public PlaytestSessionStore(
        IOptions<PlaytestSessionOptions> options,
        TimeProvider time,
        ILogger<PlaytestSessionStore<TState>> logger,
        PlaytestSessionSweepTargets sweepTargets)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(sweepTargets);

        _idleTimeout = options.Value.IdleTimeout;
        _maxLifetime = options.Value.MaxLifetime;
        _time = time;
        _logger = logger;
        sweepTargets.Add(this);
    }

    public int LiveCount => _sessions.Count;

    public PlaytestRegistration<TState> Register(Guid ownerId, Guid humanDeckId, TState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        var started = _time.GetTimestamp();
        var ended = new List<EndedSession>();
        PlaytestSessionEntry<TState>? entry = null;
        var evicted = false;
        int liveCount;
        var userLiveCount = 0;
        DateTimeOffset now;

        lock (_membership)
        {
            now = _time.GetUtcNow();

            // Expired sessions hold no cap slot, swept or not.
            foreach (var candidate in _sessions.Values)
            {
                if (ExpiryReason(candidate, now) is { } reason && EndLocked(candidate))
                {
                    ended.Add(new EndedSession(candidate, reason, _sessions.Count));
                }
            }

            var owned = _sessions.Values.Where(candidate => candidate.OwnerId == ownerId).ToList();
            while (owned.Count >= PerUserCap)
            {
                var victim = owned
                    .OrderBy(static candidate => candidate.LastTouchedAt)
                    .ThenBy(static candidate => candidate.CreatedAt)
                    .ThenBy(static candidate => candidate.SessionId, StringComparer.Ordinal)
                    .First();
                owned.Remove(victim);
                if (EndLocked(victim))
                {
                    ended.Add(new EndedSession(victim, PlaytestSessionEndReason.Evicted, _sessions.Count));
                    evicted = true;
                }
            }

            if (_sessions.Count < GlobalCap)
            {
                entry = new PlaytestSessionEntry<TState>(NewSessionId(), ownerId, humanDeckId, state, now);
                while (!_sessions.TryAdd(entry.SessionId, entry))
                {
                    entry = new PlaytestSessionEntry<TState>(NewSessionId(), ownerId, humanDeckId, state, now);
                }

                userLiveCount = owned.Count + 1;
            }

            liveCount = _sessions.Count;
        }

        foreach (var session in ended)
        {
            LogEnded(session.Entry, session.Reason, session.LiveCount, now);
        }

        if (entry is null)
        {
            DiagnosticEvents.PlaytestSessionCapacityRefused(_logger, liveCount, GlobalCap);
            return new PlaytestRegistration<TState>.CapacityReached(CapacityRetryAfter);
        }

        DiagnosticEvents.PlaytestSessionStarted(
            _logger,
            liveCount,
            userLiveCount,
            evicted,
            state.AiPolicyVersion,
            state.CapabilityVersion,
            state.SessionFingerprint,
            _time.GetElapsedTime(started).TotalMilliseconds);
        return new PlaytestRegistration<TState>.Registered(entry.Snapshot(), evicted);
    }

    public PlaytestSessionSnapshot<TState>? Find(Guid ownerId, string sessionId) =>
        FindLive(ownerId, sessionId)?.Snapshot();

    public async Task<PlaytestCommandOutcome<TState, TResult>> ExecuteAsync<TResult>(
        Guid ownerId,
        string sessionId,
        PlaytestCommandKey command,
        string expectedStateHash,
        Func<TState, CancellationToken, Task<PlaytestCommandStep<TState, TResult>>> body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(expectedStateHash);
        ArgumentNullException.ThrowIfNull(body);

        var entry = FindLive(ownerId, sessionId);
        if (entry is null)
        {
            return new PlaytestCommandOutcome<TState, TResult>.NotFound();
        }

        if (!await TryEnterGateAsync(entry, cancellationToken))
        {
            return StillLive(entry)
                ? new PlaytestCommandOutcome<TState, TResult>.GateTimeout(entry.State)
                : new PlaytestCommandOutcome<TState, TResult>.NotFound();
        }

        try
        {
            if (!StillLive(entry))
            {
                return new PlaytestCommandOutcome<TState, TResult>.NotFound();
            }

            if (entry.Ledger.TryGetDigest(command.CommandId, out var digest))
            {
                return string.Equals(digest, command.RequestDigest, StringComparison.Ordinal)
                    ? new PlaytestCommandOutcome<TState, TResult>.Replayed(entry.State)
                    : new PlaytestCommandOutcome<TState, TResult>.CommandReused();
            }

            var current = entry.State;
            if (!string.Equals(current.StateHash, expectedStateHash, StringComparison.Ordinal))
            {
                return new PlaytestCommandOutcome<TState, TResult>.StateConflict(current);
            }

            var step = await body(current, cancellationToken);
            return step switch
            {
                PlaytestCommandStep<TState, TResult>.Publish publish => Publish(entry, command, publish),
                PlaytestCommandStep<TState, TResult>.Decline decline => CommitIfLive(entry, next: null)
                    ? new PlaytestCommandOutcome<TState, TResult>.Declined(entry.State, decline.Result)
                    : new PlaytestCommandOutcome<TState, TResult>.NotFound(),
                PlaytestCommandStep<TState, TResult>.Remove remove => TryEnd(entry, remove.Reason)
                    ? new PlaytestCommandOutcome<TState, TResult>.Removed(remove.Result)
                    : new PlaytestCommandOutcome<TState, TResult>.NotFound(),
                _ => throw new InvalidOperationException("A playtest command body returned no step.")
            };
        }
        finally
        {
            entry.Gate.Release();
        }
    }

    public bool Remove(Guid ownerId, string sessionId)
    {
        var entry = FindLive(ownerId, sessionId);
        return entry is not null && TryEnd(entry, PlaytestSessionEndReason.Deleted);
    }

    public int Sweep()
    {
        var started = _time.GetTimestamp();
        var now = _time.GetUtcNow();
        var removed = 0;
        foreach (var entry in _sessions.Values)
        {
            if (ExpiryReason(entry, now) is { } reason && TryEnd(entry, reason))
            {
                removed++;
            }
        }

        DiagnosticEvents.PlaytestSessionSweepCompleted(
            _logger,
            removed,
            _sessions.Count,
            _time.GetElapsedTime(started).TotalMilliseconds);
        return removed;
    }

    private static string NewSessionId()
    {
        Span<byte> bytes = stackalloc byte[SessionIdBytes];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url.EncodeToString(bytes);
    }

    /// <summary>
    /// The owner's live entry, touched; null for an unknown, foreign, ended, or malformed
    /// handle. A foreign entry is neither touched nor expired here, so it answers exactly like
    /// an unknown one. An expired entry of the owner is removed and refused.
    /// </summary>
    private PlaytestSessionEntry<TState>? FindLive(Guid ownerId, string sessionId)
    {
        if (string.IsNullOrEmpty(sessionId) ||
            !_sessions.TryGetValue(sessionId, out var entry) ||
            entry.OwnerId != ownerId ||
            entry.Ended)
        {
            return null;
        }

        var now = _time.GetUtcNow();
        if (ExpiryReason(entry, now) is { } reason)
        {
            TryEnd(entry, reason);
            return null;
        }

        entry.Touch(now);

        // A removal that raced the touch wins.
        return entry.Ended ? null : entry;
    }

    /// <summary>False when the entry has ended or has expired, which removes it.</summary>
    private bool StillLive(PlaytestSessionEntry<TState> entry)
    {
        if (entry.Ended)
        {
            return false;
        }

        if (ExpiryReason(entry, _time.GetUtcNow()) is { } reason)
        {
            TryEnd(entry, reason);
            return false;
        }

        return true;
    }

    private async Task<bool> TryEnterGateAsync(PlaytestSessionEntry<TState> entry, CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(GateTimeout, _time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            await entry.Gate.WaitAsync(linked.Token);
            return true;
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Publishes only while the entry is still live, then records the command.</summary>
    private PlaytestCommandOutcome<TState, TResult> Publish<TResult>(
        PlaytestSessionEntry<TState> entry,
        PlaytestCommandKey command,
        PlaytestCommandStep<TState, TResult>.Publish publish)
    {
        ArgumentNullException.ThrowIfNull(publish.Next);

        if (!CommitIfLive(entry, publish.Next))
        {
            return new PlaytestCommandOutcome<TState, TResult>.NotFound();
        }

        entry.Ledger.Record(command.CommandId, command.RequestDigest);
        return new PlaytestCommandOutcome<TState, TResult>.Applied(publish.Next, publish.Result);
    }

    /// <summary>
    /// Under the store-wide lock, publishes <paramref name="next"/> (when given) only if the
    /// entry has neither ended nor expired. An expired entry is ended here, its event logged
    /// after the lock, and the answer is false.
    /// </summary>
    private bool CommitIfLive(PlaytestSessionEntry<TState> entry, TState? next)
    {
        PlaytestSessionEndReason reason;
        int liveCount;
        DateTimeOffset now;
        lock (_membership)
        {
            if (entry.Ended)
            {
                return false;
            }

            now = _time.GetUtcNow();
            if (ExpiryReason(entry, now) is not { } expired)
            {
                if (next is not null)
                {
                    entry.Publish(next);
                }

                return true;
            }

            EndLocked(entry);
            reason = expired;
            liveCount = _sessions.Count;
        }

        LogEnded(entry, reason, liveCount, now);
        return false;
    }

    private PlaytestSessionEndReason? ExpiryReason(PlaytestSessionEntry<TState> entry, DateTimeOffset now)
    {
        if (now - entry.CreatedAt >= _maxLifetime)
        {
            return PlaytestSessionEndReason.LifetimeExpired;
        }

        return now - entry.LastTouchedAt >= _idleTimeout ? PlaytestSessionEndReason.IdleExpired : null;
    }

    private bool TryEnd(PlaytestSessionEntry<TState> entry, PlaytestSessionEndReason reason)
    {
        int liveCount;
        lock (_membership)
        {
            if (!EndLocked(entry))
            {
                return false;
            }

            liveCount = _sessions.Count;
        }

        LogEnded(entry, reason, liveCount, _time.GetUtcNow());
        return true;
    }

    /// <summary>Marks the entry ended and removes it; the caller holds the store-wide lock.</summary>
    private bool EndLocked(PlaytestSessionEntry<TState> entry)
    {
        if (entry.Ended)
        {
            return false;
        }

        entry.MarkEnded();
        _sessions.TryRemove(new KeyValuePair<string, PlaytestSessionEntry<TState>>(entry.SessionId, entry));
        return true;
    }

    private void LogEnded(PlaytestSessionEntry<TState> entry, PlaytestSessionEndReason reason, int liveCount, DateTimeOffset now) =>
        DiagnosticEvents.PlaytestSessionEnded(
            _logger,
            PlaytestSessionEndReasonTokens.ToToken(reason),
            liveCount,
            (now - entry.CreatedAt).TotalSeconds,
            entry.State.SessionFingerprint);

    private sealed record EndedSession(PlaytestSessionEntry<TState> Entry, PlaytestSessionEndReason Reason, int LiveCount);
}
