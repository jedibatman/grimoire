using System.Collections.Immutable;
using System.Diagnostics;
using Grimoire.Server.Features.Decks.Contracts;
using Grimoire.Server.Features.Playtesting.Internal.Game;
using Grimoire.Server.Features.Playtesting.Internal.Persistence;
using Grimoire.Server.Features.Playtesting.Internal.Readiness;
using Grimoire.Server.Features.Playtesting.Internal.Sessions;
using Grimoire.Server.Features.Playtesting.Internal.Start;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Playtesting.Internal.Http;

/// <summary>The route tokens the transport's diagnostics carry.</summary>
internal static class PlaytestRoutes
{
    public const string Setup = PlaytestReadinessDiagnostics.SetupRoute;
    public const string Readiness = PlaytestReadinessDiagnostics.ReadinessRoute;
    public const string Start = PlaytestReadinessDiagnostics.StartRoute;
    public const string Read = "playtest_read";
    public const string Action = PlaytestReadinessDiagnostics.ActionRoute;
    public const string Advance = PlaytestReadinessDiagnostics.AdvanceRoute;
    public const string Delete = "playtest_delete";

    /// <summary>The conflict causes of the command conflict event.</summary>
    public const string StateHashCause = "state_hash";
    public const string GateTimeoutCause = "gate_timeout";
}

/// <summary>The answer of a start.</summary>
internal abstract record PlaytestStartOutcome
{
    private PlaytestStartOutcome()
    {
    }

    /// <summary>The session is registered; start does not advance the AI.</summary>
    public sealed record Started(PlaytestSessionSnapshot<PlaytestSessionState> Session) : PlaytestStartOutcome;

    /// <summary>The table is blocked; no session was created.</summary>
    public sealed record NotReady(PlaytestReadinessReport Report) : PlaytestStartOutcome;

    /// <summary>The global cap refused the start; no session was evicted.</summary>
    public sealed record Capacity(TimeSpan RetryAfter) : PlaytestStartOutcome;

    /// <summary>
    /// Readiness refused before evaluating: a missing route deck, an invalid request, or an
    /// unavailable dependency.
    /// </summary>
    public sealed record Refused(PlaytestPreparation Preparation) : PlaytestStartOutcome;
}

/// <summary>The answer of an action or continue command, in the check order of design Decision 5.</summary>
internal abstract record PlaytestCommandAnswer
{
    private PlaytestCommandAnswer()
    {
    }

    /// <summary>
    /// The command applied and the AI advanced. <see cref="AiFailureReason"/> is the rules error
    /// code of an <c>ai_failed</c> stop; the steps before it stay applied.
    /// </summary>
    public sealed record Applied(PlaytestSessionState State, string StopReason, int AiSteps, string? AiFailureReason)
        : PlaytestCommandAnswer
    {
        /// <summary>Only the outcome: the state carries the game, hashes, and cards.</summary>
        public override string ToString() => $"{nameof(Applied)} {{ StopReason = {StopReason}, AiSteps = {AiSteps} }}";
    }

    /// <summary>The same command was applied before; nothing ran.</summary>
    public sealed record Replayed(PlaytestSessionState State) : PlaytestCommandAnswer
    {
        /// <summary>Only the type name: the state carries the game, hashes, and cards.</summary>
        public override string ToString() => nameof(Replayed);
    }

    /// <summary>The action, a choice, or the rules refused it; the session is unchanged.</summary>
    public sealed record Rejected(string Reason) : PlaytestCommandAnswer;

    /// <summary>The expected hash is not the current one, or the gate timed out.</summary>
    public sealed record Conflict(PlaytestSessionState Current) : PlaytestCommandAnswer
    {
        /// <summary>Only the type name: the state carries the game, hashes, and cards.</summary>
        public override string ToString() => nameof(Conflict);
    }

    /// <summary>The command identifier was applied before with another body.</summary>
    public sealed record Reused : PlaytestCommandAnswer;

    /// <summary>A selected deck changed; the session was removed.</summary>
    public sealed record Stale(ImmutableArray<Guid> StaleDeckIds) : PlaytestCommandAnswer
    {
        /// <summary>Only the type name and count: the identifiers are the owner's decks.</summary>
        public override string ToString() => $"{nameof(Stale)} {{ Decks = {StaleDeckIds.Length} }}";
    }

    /// <summary>The freshness check could not read decks; the session stays live.</summary>
    public sealed record DecksUnavailable(DecksState State) : PlaytestCommandAnswer;

    /// <summary>No live session of this owner has this handle.</summary>
    public sealed record NotFound : PlaytestCommandAnswer;
}

/// <summary>
/// The playtest operations behind <c>/app-api/playtests/**</c>. It composes the frozen areas:
/// readiness and start (one preparation per start, a fresh seed from <see cref="PlaytestSeeds"/>,
/// the session port's new game, and registration in the store), and commands under the store's
/// gate, which runs checks 1, 2, and 4 itself; the bodies here run checks 3 and 5 to 7 and AI
/// advancement (design Decision 5). Every event it writes carries only tokens, counts, elapsed
/// times, and the store's fingerprint prefix.
/// </summary>
internal sealed class PlaytestTransport(
    IPlaytestSessionStore<PlaytestSessionState> store,
    IPlaytestReadiness readiness,
    IPlaytestDeckFreshness freshness,
    IPlaytestSession session,
    IPlaytestingAvailabilityProbe availability,
    ILogger<PlaytestTransport> logger)
{
    /// <summary>
    /// The rules shape state when it refuses every playtest operation, logged as unavailable on
    /// <paramref name="route"/>; null when the shape is available.
    /// </summary>
    public async Task<PlaytestingState?> RulesUnavailableAsync(string route, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var states = await availability.ProbeAsync(cancellationToken);
        if (states.RulesAvailable)
        {
            return null;
        }

        DiagnosticEvents.PlaytestDependencyUnavailable(
            logger,
            route,
            PlaytestReadinessDiagnostics.RulesDependency,
            PlaytestingStateTokens.ToToken(states.Rules),
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return states.Rules;
    }

    /// <summary>
    /// A route deck that is not a canonical identifier on <paramref name="route"/>
    /// (<see cref="PlaytestRoutes.Readiness"/> or <see cref="PlaytestRoutes.Start"/>), logged as
    /// the same <c>deck_not_found</c> refusal readiness logs for an unknown deck. It reads nothing.
    /// </summary>
    public void MalformedDeck(string route) =>
        DiagnosticEvents.PlaytestRequestRejected(logger, route, PlaytestReadinessDiagnostics.DeckNotFoundReason, 0);

    /// <summary>
    /// True when the route deck is not one of the owner's decks, logged on <paramref name="route"/>
    /// as the same <c>deck_not_found</c> refusal readiness logs. Asked only when the body's
    /// opponent list is invalid, so that answer still comes before any opponent check; any other
    /// read, including an unavailable one, answers false and the body's <c>400</c> stands.
    /// </summary>
    public async Task<bool> DeckNotFoundAsync(string route, Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        if (await readiness.ReadSetupAsync(ownerId, deckId, cancellationToken) is not PlaytestSetupRead.DeckNotFound)
        {
            return false;
        }

        DiagnosticEvents.PlaytestRequestRejected(
            logger,
            route,
            PlaytestReadinessDiagnostics.DeckNotFoundReason,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return true;
    }

    public async Task<PlaytestSetupRead> ReadSetupAsync(Guid ownerId, Guid deckId, CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var read = await readiness.ReadSetupAsync(ownerId, deckId, cancellationToken);
        PlaytestReadinessDiagnostics.Setup(logger, read, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return read;
    }

    /// <summary>A non-mutating preview of the start evaluation with its own fresh seed; it reserves nothing.</summary>
    public async Task<PlaytestPreparation> CheckReadinessAsync(
        Guid ownerId,
        Guid deckId,
        PlaytestTableBody body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var started = Stopwatch.GetTimestamp();
        var preparation = await readiness.PrepareAsync(
            ownerId,
            new PlaytestTableRequest(deckId, body.OpponentDeckIds),
            PlaytestSeeds.Generate(),
            cancellationToken);
        PlaytestReadinessDiagnostics.Preparation(
            logger,
            PlaytestRoutes.Readiness,
            preparation,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return preparation;
    }

    /// <summary>
    /// One preparation (every input loaded once), the new game from its table, and registration
    /// under the store's caps. Readiness and the build run outside any store lock; the AI does
    /// not advance.
    /// </summary>
    public async Task<PlaytestStartOutcome> StartAsync(
        Guid ownerId,
        Guid deckId,
        PlaytestTableBody body,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        var started = Stopwatch.GetTimestamp();
        var preparation = await readiness.PrepareAsync(
            ownerId,
            new PlaytestTableRequest(deckId, body.OpponentDeckIds),
            PlaytestSeeds.Generate(),
            cancellationToken);
        PlaytestReadinessDiagnostics.Preparation(
            logger,
            PlaytestRoutes.Start,
            preparation,
            Stopwatch.GetElapsedTime(started).TotalMilliseconds);

        if (preparation is not PlaytestPreparation.Prepared prepared)
        {
            return new PlaytestStartOutcome.Refused(preparation);
        }

        if (!prepared.Report.Ready)
        {
            return new PlaytestStartOutcome.NotReady(prepared.Report);
        }

        var created = session.Start(prepared.Table);
        if (!created.IsSuccess)
        {
            // A ready table always makes a game; a refusal is a defect, not a client answer.
            throw new InvalidOperationException("The rules engine refused a ready playtest table: " + created.Error.Code);
        }

        return store.Register(ownerId, deckId, created.Value) switch
        {
            PlaytestRegistration<PlaytestSessionState>.Registered registered => new PlaytestStartOutcome.Started(registered.Session),
            PlaytestRegistration<PlaytestSessionState>.CapacityReached capacity => new PlaytestStartOutcome.Capacity(capacity.RetryAfter),
            _ => throw new InvalidOperationException("Unknown playtest registration result."),
        };
    }

    /// <summary>The owner's live session, without the gate; null for every other handle.</summary>
    public PlaytestSessionSnapshot<PlaytestSessionState>? Find(Guid ownerId, string sessionId) =>
        store.Find(ownerId, sessionId);

    /// <summary>Ends the owner's live session without waiting for its gate; false for every other handle.</summary>
    public bool Delete(Guid ownerId, string sessionId) => store.Remove(ownerId, sessionId);

    /// <summary>The <c>p1</c> read model of a state.</summary>
    public PlaytestPlayerView View(PlaytestSessionState state) => session.View(state);

    /// <summary>
    /// An action. Under the gate, after the store's live-entry, ledger, and expected-hash
    /// checks: the action and its mapped choices against <c>p1</c>'s current legal actions and
    /// published options (check 5), the freshness of the four decks (check 6), the engine's
    /// untrusted boundary with the server's own hash (check 7), and then the AI advance with the
    /// step budget. Check 3 needs no code here: a removed session is never live, and a finished
    /// game publishes no legal action, so check 5 refuses any action on it.
    /// </summary>
    public async Task<PlaytestCommandAnswer> ActAsync(
        Guid ownerId,
        string sessionId,
        PlaytestActionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var started = Stopwatch.GetTimestamp();
        var outcome = await store.ExecuteAsync<CommandStep>(
            ownerId,
            sessionId,
            new PlaytestCommandKey(command.CommandId, command.RequestDigest),
            command.ExpectedStateHash,
            async (state, token) =>
            {
                var bound = session.BindHumanAction(state, command.ActionId, command.Input);
                if (!bound.IsSuccess)
                {
                    return Decline(new CommandStep.Rejected(bound.Error.Code));
                }

                if (await CheckFreshnessAsync(ownerId, state, PlaytestRoutes.Action, started, token) is { } refusal)
                {
                    return refusal;
                }

                var applied = session.ApplyHumanAction(state, command.ActionId, command.Input);
                return applied.IsSuccess
                    ? Advance(applied.Value)
                    : Decline(new CommandStep.Rejected(applied.Error.Code));
            },
            cancellationToken);
        return Answer(PlaytestRoutes.Action, outcome, started);
    }

    /// <summary>
    /// A continue. Under the gate, after the store's checks: only a session whose last AI stop
    /// was <c>budget_exhausted</c> may continue (any other answers <c>nothing_to_advance</c>
    /// before any deck is read), then the freshness check, then one more AI budget. An advance
    /// stops at <c>budget_exhausted</c> only while an AI choice is pending, so that stop reason
    /// is exactly "the next choice belongs to an AI seat".
    /// </summary>
    public async Task<PlaytestCommandAnswer> AdvanceAsync(
        Guid ownerId,
        string sessionId,
        PlaytestAdvanceCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var started = Stopwatch.GetTimestamp();
        var outcome = await store.ExecuteAsync<CommandStep>(
            ownerId,
            sessionId,
            new PlaytestCommandKey(command.CommandId, command.RequestDigest),
            command.ExpectedStateHash,
            async (state, token) =>
            {
                if (!string.Equals(state.LastStopReason, PlaytestStopReasons.BudgetExhausted, StringComparison.Ordinal))
                {
                    return Decline(new CommandStep.Rejected(PlaytestProblemTypes.NothingToAdvance));
                }

                if (await CheckFreshnessAsync(ownerId, state, PlaytestRoutes.Advance, started, token) is { } refusal)
                {
                    return refusal;
                }

                return Advance(state);
            },
            cancellationToken);
        return Answer(PlaytestRoutes.Advance, outcome, started);
    }

    private static PlaytestCommandStep<PlaytestSessionState, CommandStep> Decline(CommandStep result) =>
        new PlaytestCommandStep<PlaytestSessionState, CommandStep>.Decline(result);

    /// <summary>Check 6: a stale table removes the session; unavailable decks leave it live.</summary>
    private async Task<PlaytestCommandStep<PlaytestSessionState, CommandStep>?> CheckFreshnessAsync(
        Guid ownerId,
        PlaytestSessionState state,
        string route,
        long started,
        CancellationToken cancellationToken)
    {
        var fresh = await freshness.CheckAsync(ownerId, state.Table, cancellationToken);
        PlaytestReadinessDiagnostics.Freshness(logger, route, fresh, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return fresh switch
        {
            PlaytestFreshness.Fresh => null,
            PlaytestFreshness.Stale stale => new PlaytestCommandStep<PlaytestSessionState, CommandStep>.Remove(
                PlaytestSessionEndReason.Stale,
                new CommandStep.Stale(stale.StaleDeckIds)),
            PlaytestFreshness.DecksUnavailable unavailable => Decline(new CommandStep.DecksUnavailable(unavailable.State)),
            _ => throw new InvalidOperationException("Unknown freshness result."),
        };
    }

    /// <summary>Advances the AI seats with the step budget and publishes the result, applied steps and all.</summary>
    private PlaytestCommandStep<PlaytestSessionState, CommandStep> Advance(PlaytestSessionState state)
    {
        var advance = session.AdvanceAi(state, PlaytestStopReasons.StepBudget);
        return new PlaytestCommandStep<PlaytestSessionState, CommandStep>.Publish(
            advance.State,
            new CommandStep.Advanced(advance.StopReason, advance.Steps, advance.Failure?.Code));
    }

    private PlaytestCommandAnswer Answer(
        string route,
        PlaytestCommandOutcome<PlaytestSessionState, CommandStep> outcome,
        long started)
    {
        var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        switch (outcome)
        {
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.Applied { Result: CommandStep.Advanced advanced } applied:
                DiagnosticEvents.PlaytestCommandApplied(
                    logger,
                    route,
                    advanced.StopReason,
                    advanced.Steps,
                    applied.State.SessionFingerprint,
                    elapsed);
                return new PlaytestCommandAnswer.Applied(applied.State, advanced.StopReason, advanced.Steps, advanced.FailureCode);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.Declined { Result: CommandStep.Rejected rejected }:
                DiagnosticEvents.PlaytestCommandRejected(logger, route, rejected.Reason, elapsed);
                return new PlaytestCommandAnswer.Rejected(rejected.Reason);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.Declined { Result: CommandStep.DecksUnavailable unavailable }:
                // The freshness check already logged the unavailable dependency.
                return new PlaytestCommandAnswer.DecksUnavailable(unavailable.State);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.Removed { Result: CommandStep.Stale stale }:
                DiagnosticEvents.PlaytestCommandStale(logger, route, stale.StaleDeckIds.Length, elapsed);
                return new PlaytestCommandAnswer.Stale(stale.StaleDeckIds);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.Replayed replayed:
                DiagnosticEvents.PlaytestCommandReplayed(logger, route, elapsed);
                return new PlaytestCommandAnswer.Replayed(replayed.Current);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.CommandReused:
                DiagnosticEvents.PlaytestCommandReused(logger, route, elapsed);
                return new PlaytestCommandAnswer.Reused();
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.StateConflict conflict:
                DiagnosticEvents.PlaytestCommandConflict(logger, route, PlaytestRoutes.StateHashCause, elapsed);
                return new PlaytestCommandAnswer.Conflict(conflict.Current);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.GateTimeout timeout:
                DiagnosticEvents.PlaytestCommandConflict(logger, route, PlaytestRoutes.GateTimeoutCause, elapsed);
                return new PlaytestCommandAnswer.Conflict(timeout.Current);
            case PlaytestCommandOutcome<PlaytestSessionState, CommandStep>.NotFound:
                return new PlaytestCommandAnswer.NotFound();
            default:
                throw new InvalidOperationException("Unknown playtest command outcome.");
        }
    }

    /// <summary>What a command body decided under the gate.</summary>
    private abstract record CommandStep
    {
        private CommandStep()
        {
        }

        public sealed record Advanced(string StopReason, int Steps, string? FailureCode) : CommandStep;

        public sealed record Rejected(string Reason) : CommandStep;

        public sealed record DecksUnavailable(DecksState State) : CommandStep;

        public sealed record Stale(ImmutableArray<Guid> StaleDeckIds) : CommandStep;
    }
}
