using System.Text;

namespace Grimoire.Server.Features.Playtesting.Internal.Sessions;

/// <summary>
/// What the session store reads from the otherwise opaque state it keeps: the hash it
/// compares a command's expected hash with, and the values its diagnostics carry.
/// </summary>
internal interface IPlaytestStoredState
{
    /// <summary>The current public state hash.</summary>
    string StateHash { get; }

    /// <summary>The session fingerprint; diagnostics log only its first 12 characters.</summary>
    string SessionFingerprint { get; }

    /// <summary>The AI policy version the opponents use.</summary>
    string AiPolicyVersion { get; }

    /// <summary>The capability bundle version the table was built with.</summary>
    string CapabilityVersion { get; }
}

/// <summary>Why a session left the store.</summary>
internal enum PlaytestSessionEndReason
{
    /// <summary>The owner deleted it.</summary>
    Deleted,

    /// <summary>No successful request touched it within the idle timeout.</summary>
    IdleExpired,

    /// <summary>It reached the absolute lifetime.</summary>
    LifetimeExpired,

    /// <summary>The owner started another session at the per-user cap and this one was the least recently touched.</summary>
    Evicted,

    /// <summary>The pre-action freshness check found a changed deck.</summary>
    Stale
}

/// <summary>The diagnostic tokens of <see cref="PlaytestSessionEndReason"/>.</summary>
internal static class PlaytestSessionEndReasonTokens
{
    public const string Deleted = "deleted";
    public const string IdleExpired = "idle_expired";
    public const string LifetimeExpired = "lifetime_expired";
    public const string Evicted = "evicted";
    public const string Stale = "stale";

    public static string ToToken(PlaytestSessionEndReason reason)
    {
        return reason switch
        {
            PlaytestSessionEndReason.Deleted => Deleted,
            PlaytestSessionEndReason.IdleExpired => IdleExpired,
            PlaytestSessionEndReason.LifetimeExpired => LifetimeExpired,
            PlaytestSessionEndReason.Evicted => Evicted,
            PlaytestSessionEndReason.Stale => Stale,
            _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null)
        };
    }
}

/// <summary>A live session as the store last published it.</summary>
/// <param name="SessionId">The opaque handle: 128 random bits as 22 unpadded base64url characters.</param>
/// <param name="OwnerId">The owner's user identifier.</param>
/// <param name="HumanDeckId">The deck the owner plays.</param>
/// <param name="State">The published state.</param>
/// <param name="CreatedAt">When the session was registered.</param>
/// <param name="LastTouchedAt">When the owner's last request found it.</param>
internal sealed record PlaytestSessionSnapshot<TState>(
    string SessionId,
    Guid OwnerId,
    Guid HumanDeckId,
    TState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastTouchedAt)
    where TState : class, IPlaytestStoredState
{
    /// <summary>Prints only the two times: the handle, the owner, and the state never reach a string.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("CreatedAt = ").Append(CreatedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture))
            .Append(", LastTouchedAt = ").Append(LastTouchedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }
}

/// <summary>The answer of a registration.</summary>
internal abstract record PlaytestRegistration<TState>
    where TState : class, IPlaytestStoredState
{
    private PlaytestRegistration()
    {
    }

    /// <summary>
    /// The session is live. <see cref="EvictedOwnSession"/> is true when the owner's least
    /// recently touched session was removed to stay within the per-user cap.
    /// </summary>
    public sealed record Registered(PlaytestSessionSnapshot<TState> Session, bool EvictedOwnSession)
        : PlaytestRegistration<TState>;

    /// <summary>
    /// The global cap is reached and the owner is under their own cap; nothing was registered
    /// and no other user's session was evicted.
    /// </summary>
    public sealed record CapacityReached(TimeSpan RetryAfter) : PlaytestRegistration<TState>;
}

/// <summary>A command's idempotency key.</summary>
/// <param name="CommandId">The client-generated command identifier.</param>
/// <param name="RequestDigest">The SHA-256 of the request's canonical JSON, as lowercase hexadecimal.</param>
internal sealed record PlaytestCommandKey(Guid CommandId, string RequestDigest);

/// <summary>What a command body decided after the store's checks passed, under the gate.</summary>
internal abstract record PlaytestCommandStep<TState, TResult>
    where TState : class, IPlaytestStoredState
{
    private PlaytestCommandStep()
    {
    }

    /// <summary>Publish <see cref="Next"/> if the session is still live, and record the command.</summary>
    public sealed record Publish(TState Next, TResult Result) : PlaytestCommandStep<TState, TResult>;

    /// <summary>Publish nothing and record nothing; the session stays live.</summary>
    public sealed record Decline(TResult Result) : PlaytestCommandStep<TState, TResult>;

    /// <summary>Remove the session for <see cref="Reason"/>, publish nothing, and record nothing.</summary>
    public sealed record Remove(PlaytestSessionEndReason Reason, TResult Result) : PlaytestCommandStep<TState, TResult>;
}

/// <summary>The answer of a command, in the check order of the store.</summary>
internal abstract record PlaytestCommandOutcome<TState, TResult>
    where TState : class, IPlaytestStoredState
{
    private PlaytestCommandOutcome()
    {
    }

    /// <summary>The body's next state was published and the command recorded.</summary>
    public sealed record Applied(TState State, TResult Result) : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>The body declined; <see cref="Current"/> is the unchanged published state.</summary>
    public sealed record Declined(TState Current, TResult Result) : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>The body removed the session.</summary>
    public sealed record Removed(TResult Result) : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>
    /// The same command identifier with the same digest was applied before; nothing ran,
    /// whatever the expected hash. <see cref="Current"/> is the published state. It carries
    /// no result: the replay answer is the current read model with <c>replayed: true</c> and
    /// no AI steps, built from <see cref="Current"/>.
    /// </summary>
    public sealed record Replayed(TState Current) : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>
    /// The session is unknown, expired, deleted, evicted, foreign, or malformed, or was
    /// removed while the command ran; nothing was published.
    /// </summary>
    public sealed record NotFound : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>The command identifier was applied before with a different digest.</summary>
    public sealed record CommandReused : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>The expected hash differs from <see cref="Current"/>'s.</summary>
    public sealed record StateConflict(TState Current) : PlaytestCommandOutcome<TState, TResult>;

    /// <summary>The gate was not acquired within its timeout.</summary>
    public sealed record GateTimeout(TState Current) : PlaytestCommandOutcome<TState, TResult>;
}

/// <summary>
/// The in-process session store of the one <c>web</c> process, generic over the state it
/// keeps. Only the <c>web</c> runtime mode registers it. Every lookup is owner-scoped: a
/// session of another owner answers exactly like an unknown one. Lookups refuse an expired
/// session lazily, before any sweep; every request that finds the owner's live session
/// touches it. Removal never waits for a session's gate.
/// </summary>
internal interface IPlaytestSessionStore<TState>
    where TState : class, IPlaytestStoredState
{
    /// <summary>The number of live sessions.</summary>
    int LiveCount { get; }

    /// <summary>
    /// Registers a new session under a short store-wide lock that enforces the caps: at the
    /// per-user cap the owner's least recently touched session is evicted; at the global cap
    /// an owner under their own cap is refused.
    /// </summary>
    PlaytestRegistration<TState> Register(Guid ownerId, Guid humanDeckId, TState state);

    /// <summary>The owner's live session, without taking its gate; null otherwise.</summary>
    PlaytestSessionSnapshot<TState>? Find(Guid ownerId, string sessionId);

    /// <summary>
    /// Runs a command under the session's gate. In order, stopping at the first failure: the
    /// gate (a timeout answers <see cref="PlaytestCommandOutcome{TState,TResult}.GateTimeout"/>),
    /// a live entry, the idempotency ledger of the last 16 applied commands, and the expected
    /// state hash; then <paramref name="body"/> runs the remaining checks and decides. A
    /// result is published only while the entry is still live. The session status check
    /// (check 3) runs inside the body, after the hash: a stale session is removed when it is
    /// found stale, so a live entry is never stale and the order changes no answer.
    /// </summary>
    Task<PlaytestCommandOutcome<TState, TResult>> ExecuteAsync<TResult>(
        Guid ownerId,
        string sessionId,
        PlaytestCommandKey command,
        string expectedStateHash,
        Func<TState, CancellationToken, Task<PlaytestCommandStep<TState, TResult>>> body,
        CancellationToken cancellationToken);

    /// <summary>Deletes the owner's live session; false when there is none.</summary>
    bool Remove(Guid ownerId, string sessionId);

    /// <summary>Removes every expired session and returns how many it removed.</summary>
    int Sweep();
}
