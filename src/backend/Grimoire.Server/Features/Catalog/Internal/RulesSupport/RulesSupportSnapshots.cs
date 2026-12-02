using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Diagnostics;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The outcome of a rules support snapshot read.</summary>
internal abstract record RulesSupportRead
{
    private RulesSupportRead()
    {
    }

    /// <summary>A snapshot of the latest completed import the read observed, or of a later one.</summary>
    public sealed record Ready(RulesSupportSnapshot Snapshot) : RulesSupportRead;

    /// <summary>
    /// The catalog cannot be read, in <paramref name="State"/> for <paramref name="Reason"/>:
    /// readiness's own reason, or <c>catalog_privilege_denied</c> after a <c>42501</c>.
    /// </summary>
    public sealed record CatalogUnavailable(CatalogState State, string Reason) : RulesSupportRead;

    /// <summary>
    /// Rules support is unavailable for <paramref name="Reason"/>: a manifest reason, or
    /// <c>snapshot_failed</c> (<see cref="RulesSupportUnavailableReasons"/>).
    /// </summary>
    public sealed record SupportUnavailable(string Reason) : RulesSupportRead;
}

/// <summary>
/// The format snapshot's internal read (design Decision 10), for the format routes and the
/// mechanic glossary. It awaits the one shared build and exposes, through the snapshot, each
/// card's stored keywords, legal formats, decision, and effective tier. It computes no
/// per-capability or per-keyword counts. It refuses only an absent or incompatible catalog, so a
/// caller checks catalog readiness first, as the format routes do (Decision 6), when a catalog
/// that is not ready must not be read.
/// </summary>
internal interface IRulesSupportReads
{
    Task<RulesSupportRead> GetAsync(CancellationToken cancellationToken);
}

/// <summary>A failed build remembered against an import (design Decision 5).</summary>
/// <param name="ImportId">The import the build's transaction read, or the one it started with when it failed before that read; null when the catalog had no completed import.</param>
/// <param name="Failures">The consecutive failures for that import.</param>
/// <param name="RetryAt">Until then, reads for that import get <paramref name="Answer"/> and start no build.</param>
internal sealed record RulesSupportFailure(Guid? ImportId, int Failures, DateTimeOffset RetryAt, RulesSupportRead Answer);

/// <summary>
/// The format snapshot's lifecycle (design Decision 5). A read observes the latest completed
/// import and is served from memory when the snapshot is of that import or a later one.
/// Otherwise it waits for the one build in flight, starting it if none runs, and accepts its
/// snapshot only when it is at least as new as the import it observed. Builds run on the host's
/// stopping token, never a request's. A failed build is remembered against the import its
/// transaction read and answered at once until its backoff expires; a build cancelled at
/// shutdown is not a failure.
/// </summary>
internal sealed class RulesSupportSnapshots : IRulesSupportReads, IDisposable
{
    public static readonly TimeSpan InitialBackoff = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaximumBackoff = TimeSpan.FromMinutes(15);

    private readonly ICatalogSupportManifest _manifest;
    private readonly IRulesSupportCardSource _source;
    private readonly ICatalogReadinessInvalidation _readinessInvalidation;
    private readonly TimeProvider _time;
    private readonly ILogger<RulesSupportSnapshots> _logger;
    private readonly CancellationTokenSource _stopping;
    private readonly Lock _gate = new();

    private RulesSupportSnapshot? _snapshot;
    private RulesSupportFailure? _failure;
    private TaskCompletionSource<BuildOutcome>? _build;
    private volatile bool _disposed;

    public RulesSupportSnapshots(
        ICatalogSupportManifest manifest,
        IRulesSupportCardSource source,
        ICatalogReadinessInvalidation readinessInvalidation,
        TimeProvider time,
        IHostApplicationLifetime lifetime,
        ILogger<RulesSupportSnapshots> logger)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(readinessInvalidation);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(lifetime);
        ArgumentNullException.ThrowIfNull(logger);

        _manifest = manifest;
        _source = source;
        _readinessInvalidation = readinessInvalidation;
        _time = time;
        _logger = logger;
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    }

    /// <summary>The published snapshot, or null before the first build.</summary>
    internal RulesSupportSnapshot? Current
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    /// <summary>The remembered failure, or null.</summary>
    internal RulesSupportFailure? RememberedFailure
    {
        get
        {
            lock (_gate)
            {
                return _failure;
            }
        }
    }

    /// <summary>The backoff after <paramref name="failures"/> consecutive failures for one import: 30 seconds, doubling, at most 15 minutes.</summary>
    internal static TimeSpan Backoff(int failures)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(failures);
        var backoff = InitialBackoff * Math.Pow(2, Math.Min(failures - 1, 10));
        return backoff < MaximumBackoff ? backoff : MaximumBackoff;
    }

    public async Task<RulesSupportRead> GetAsync(CancellationToken cancellationToken)
    {
        await _manifest.EnsureLoadedAsync(cancellationToken);
        if (RulesSupportUnavailableReasons.ForManifest(_manifest.Availability) is { } reason)
        {
            return new RulesSupportRead.SupportUnavailable(reason);
        }

        return await _source.ObserveAsync(cancellationToken) switch
        {
            RulesSupportObservation.Observed observed => await AwaitSnapshotAsync(observed.Import, cancellationToken),
            RulesSupportObservation.Unavailable unavailable => new RulesSupportRead.CatalogUnavailable(unavailable.State, unavailable.Reason),
            var other => throw new InvalidOperationException($"Unknown observation {other.GetType().Name}."),
        };
    }

    /// <summary>
    /// The startup build: after the manifest has loaded and is available, observe readiness and
    /// the latest completed import, and build only when the catalog is available. Cancelling
    /// <paramref name="cancellationToken"/> stops the wait, not the build; it never throws.
    /// </summary>
    internal async Task WarmAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_manifest.Availability != CatalogSupportManifestAvailability.Available)
            {
                return;
            }

            if (await _source.ObserveAsync(cancellationToken) is RulesSupportObservation.Observed { State: CatalogState.Available } observed)
            {
                await AwaitSnapshotAsync(observed.Import, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped with the host, or the build was cancelled at shutdown.
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The observation failed before any build started: nothing is remembered, and the
            // first format read observes again. A build's own failure is answered, not thrown.
        }
    }

    /// <summary>
    /// Cancels the build in flight, and any later one, and awaits it; for host shutdown. A host
    /// may stop again after it has been disposed (a host run with <c>RunAsync</c> stops and
    /// disposes itself, then its owner stops it), so after disposal this does nothing: every
    /// build already ended when the host first stopped.
    /// </summary>
    internal async Task StopBuildsAsync()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await _stopping.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        TaskCompletionSource<BuildOutcome>? build;
        lock (_gate)
        {
            build = _build;
        }

        if (build is not null)
        {
            await build.Task;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _stopping.Dispose();
    }

    private async Task<RulesSupportRead> AwaitSnapshotAsync(RulesSupportImport? observed, CancellationToken cancellationToken)
    {
        while (true)
        {
            Task<BuildOutcome> build;
            lock (_gate)
            {
                if (_snapshot is { } snapshot && RulesSupportImport.Compare(snapshot.Import, observed) >= 0)
                {
                    return new RulesSupportRead.Ready(snapshot);
                }

                if (_failure is { } failure && failure.ImportId == observed?.Id && _time.GetUtcNow() < failure.RetryAt)
                {
                    return failure.Answer;
                }

                build = (_build ??= Start(observed)).Task;
            }

            // A cancelled read stops waiting; the build runs on.
            switch (await build.WaitAsync(cancellationToken))
            {
                case BuildOutcome.Built built when RulesSupportImport.Compare(built.Snapshot.Import, observed) >= 0:
                    return new RulesSupportRead.Ready(built.Snapshot);
                case BuildOutcome.Built:
                    // A build that started before this read observed a newer import: wait for, or
                    // start, the next one.
                    continue;
                case BuildOutcome.Answered { Remembered: true } answered when RulesSupportImport.Compare(answered.Import, observed) < 0:
                    // The build this read joined failed on an older import than the one it
                    // observed: that failure is remembered for the older import only, so start or
                    // join the next build, which reads at least this one.
                    continue;
                case BuildOutcome.Answered answered:
                    return answered.Answer;
                default:
                    throw new OperationCanceledException("The rules support snapshot build stopped with the host.");
            }
        }
    }

    /// <summary>Starts a build with the import that <paramref name="observed"/> names; the caller holds the gate.</summary>
    private TaskCompletionSource<BuildOutcome> Start(RulesSupportImport? observed)
    {
        var completion = new TaskCompletionSource<BuildOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = Task.Run(() => RunAsync(completion, observed), CancellationToken.None);
        return completion;
    }

    /// <summary>
    /// Runs one build and always completes <paramref name="completion"/>, clearing the build in
    /// flight first, whatever throws; a failure once the host is stopping is a cancellation.
    /// </summary>
    private async Task RunAsync(TaskCompletionSource<BuildOutcome> completion, RulesSupportImport? observed)
    {
        var started = _time.GetTimestamp();
        var token = CancellationToken.None;
        RulesSupportSnapshotBuilder? builder = null;
        BuildOutcome? outcome = null;
        try
        {
            token = _stopping.Token;
            token.ThrowIfCancellationRequested();
            builder = new RulesSupportSnapshotBuilder(_manifest.Manifest, CapabilityTaxonomy.Embedded);
            var read = await _source.ReadAsync(builder, token);
            outcome = read switch
            {
                RulesSupportCardsRead.Completed => Publish(completion, builder.Build(), started),
                RulesSupportCardsRead.Unavailable unavailable => Finish(
                    completion,
                    new BuildOutcome.Answered(new RulesSupportRead.CatalogUnavailable(unavailable.State, unavailable.Reason))),
                _ => throw new InvalidOperationException($"Unknown read {read.GetType().Name}."),
            };
        }
        catch (Exception) when (token.IsCancellationRequested || _disposed)
        {
            // Shutdown is not a failure, whatever the cancelled or disposed read threw: nothing
            // is logged or remembered.
            outcome = Finish(completion, new BuildOutcome.Cancelled());
        }
        catch (Exception exception)
        {
            outcome = Remember(completion, exception, builder is { Began: true } ? builder.Import : observed, started);
        }
        finally
        {
            if (outcome is null)
            {
                // Something threw past the handlers (a failure event's own logging, say): the
                // build still ends, so no waiter or shutdown waits on it forever.
                outcome = Finish(completion, new BuildOutcome.Cancelled());
            }

            completion.TrySetResult(outcome);
        }
    }

    private BuildOutcome.Built Publish(TaskCompletionSource<BuildOutcome> completion, RulesSupportSnapshot snapshot, long started)
    {
        lock (_gate)
        {
            if (_snapshot is null || RulesSupportImport.Compare(snapshot.Import, _snapshot.Import) >= 0)
            {
                _snapshot = snapshot;
            }

            _failure = null;
            Clear(completion);
        }

        DiagnosticEvents.CatalogRulesSupportSnapshotBuilt(
            _logger,
            snapshot.Import?.Id,
            snapshot.CardCount,
            _time.GetElapsedTime(started).TotalMilliseconds);
        return new BuildOutcome.Built(snapshot);
    }

    /// <summary>
    /// Remembers a failure against <paramref name="importId"/>: a privilege denial invalidates
    /// readiness and answers as catalog-unavailable, any other failure as <c>snapshot_failed</c>.
    /// </summary>
    private BuildOutcome.Answered Remember(TaskCompletionSource<BuildOutcome> completion, Exception exception, RulesSupportImport? import, long started)
    {
        var importId = import?.Id;
        var denied = CatalogReadFailures.IsPrivilegeDenied(exception);
        if (denied)
        {
            _readinessInvalidation.Invalidate();
        }

        RulesSupportRead answer = denied
            ? new RulesSupportRead.CatalogUnavailable(CatalogState.Incompatible, CatalogReadFailures.PrivilegeDeniedReason)
            : new RulesSupportRead.SupportUnavailable(RulesSupportUnavailableReasons.SnapshotFailed);
        RulesSupportFailure failure;
        lock (_gate)
        {
            var failures = _failure is { } previous && previous.ImportId == importId ? previous.Failures + 1 : 1;
            failure = new RulesSupportFailure(importId, failures, _time.GetUtcNow() + Backoff(failures), answer);
            _failure = failure;
            Clear(completion);
        }

        DiagnosticEvents.CatalogRulesSupportSnapshotFailed(
            _logger,
            importId,
            failure.Failures,
            Backoff(failure.Failures).TotalSeconds,
            denied ? DiagnosticEvents.RulesSupportSnapshotCatalogUnavailable : DiagnosticEvents.RulesSupportSnapshotFailedOutcome,
            exception.GetType().Name,
            _time.GetElapsedTime(started).TotalMilliseconds);
        return new BuildOutcome.Answered(answer, import, Remembered: true);
    }

    private BuildOutcome Finish(TaskCompletionSource<BuildOutcome> completion, BuildOutcome outcome)
    {
        lock (_gate)
        {
            Clear(completion);
        }

        return outcome;
    }

    /// <summary>
    /// Clears the build in flight before its completion is set, so a waiter that loops never
    /// re-awaits a finished build. The caller holds the gate.
    /// </summary>
    private void Clear(TaskCompletionSource<BuildOutcome> completion)
    {
        if (ReferenceEquals(_build, completion))
        {
            _build = null;
        }
    }

    private abstract record BuildOutcome
    {
        public sealed record Built(RulesSupportSnapshot Snapshot) : BuildOutcome;

        /// <summary>An answer; <paramref name="Remembered"/> when it is a failure remembered against <paramref name="Import"/>.</summary>
        public sealed record Answered(RulesSupportRead Answer, RulesSupportImport? Import = null, bool Remembered = false) : BuildOutcome;

        public sealed record Cancelled : BuildOutcome;
    }
}
