using Grimoire.GameRules.Compilation;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;
using Grimoire.Server.IntegrationTests.Catalog.Support;
using Grimoire.Server.IntegrationTests.Diagnostics;
using Grimoire.Server.IntegrationTests.Persistence;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Catalog.RulesSupport;

/// <summary>
/// The format snapshot's lifecycle (report-engine-coverage design Decision 5), driven through a
/// scripted facts stream and a manual clock: one shared build, waiters that accept only a
/// snapshot at least as new as the import they observed, builds that outlive a cancelled read,
/// and failures remembered per import with backoff. No database.
/// </summary>
public sealed class RulesSupportSnapshotsTests : IDisposable
{
    private static readonly RulesSupportImport First = new(
        Guid.Parse("10000000-0000-0000-0000-0000000000a1"),
        new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Unspecified),
        new DateTime(2026, 11, 20, 9, 0, 0, DateTimeKind.Unspecified));

    private static readonly RulesSupportImport Second = new(
        Guid.Parse("10000000-0000-0000-0000-0000000000a2"),
        new DateTime(2026, 11, 21, 10, 0, 0, DateTimeKind.Unspecified),
        new DateTime(2026, 11, 21, 9, 0, 0, DateTimeKind.Unspecified));

    private readonly ScriptedSource _source = new() { Latest = First };
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingReadinessInvalidation _invalidations = new();
    private readonly TestLogCollectorProvider _logs = new();
    private readonly ILoggerFactory _loggers;
    private readonly ApplicationLifetime _lifetime = new(NullLogger<ApplicationLifetime>.Instance);
    private readonly RulesSupportSnapshots _snapshots;

    public RulesSupportSnapshotsTests()
    {
        _loggers = LoggerFactory.Create(builder => builder.AddProvider(_logs));
        _snapshots = Create(TestSupportManifests.WalkFixture());
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _snapshots.Dispose();
        _loggers.Dispose();
    }

    [Fact]
    public async Task ConcurrentReadsShareOneBuildAndALaterReadIsServedFromMemory()
    {
        var gate = _source.GateNextRead();

        var reads = Enumerable.Range(0, 5).Select(_ => _snapshots.GetAsync(Cancellation)).ToArray();
        await _source.WaitForReadsAsync(1);
        Assert.All(reads, static read => Assert.False(read.IsCompleted));
        gate.SetResult();
        var answers = await Task.WhenAll(reads);

        var snapshot = Assert.IsType<RulesSupportRead.Ready>(answers[0]).Snapshot;
        Assert.All(answers, answer => Assert.Same(snapshot, Assert.IsType<RulesSupportRead.Ready>(answer).Snapshot));
        Assert.Same(First, snapshot.Import);
        Assert.Same(snapshot, Assert.IsType<RulesSupportRead.Ready>(await _snapshots.GetAsync(Cancellation)).Snapshot);
        Assert.Equal(1, _source.Reads);
        Assert.Equal(6, _source.Observations);
        Assert.Equal([1510], _logs.Entries.Select(static entry => entry.EventId.Id));
    }

    [Fact]
    public async Task AWaiterThatObservedANewerImportWaitsForTheNextBuild()
    {
        var gate = _source.GateNextRead();
        var older = _snapshots.GetAsync(Cancellation);
        await _source.WaitForReadsAsync(1);

        _source.Latest = Second;
        var newer = _snapshots.GetAsync(Cancellation);
        gate.SetResult();

        Assert.Same(First, Assert.IsType<RulesSupportRead.Ready>(await older).Snapshot.Import);
        Assert.Same(Second, Assert.IsType<RulesSupportRead.Ready>(await newer).Snapshot.Import);
        Assert.Equal(2, _source.Reads);
        Assert.Same(Second, _snapshots.Current!.Import);
    }

    [Fact]
    public async Task AWaiterThatJoinedABuildThatFailedOnAnOlderImportWaitsForTheNextBuild()
    {
        var gate = _source.GateNextRead();
        _source.Failure = new InvalidOperationException("scripted");
        _source.FailOnce = true;
        var older = _snapshots.GetAsync(Cancellation);
        await _source.WaitForReadsAsync(1);

        _source.Latest = Second;
        var newer = _snapshots.GetAsync(Cancellation);
        gate.SetResult();

        Assert.Equal(RulesSupportUnavailableReasons.SnapshotFailed, Assert.IsType<RulesSupportRead.SupportUnavailable>(await older).Reason);
        Assert.Same(Second, Assert.IsType<RulesSupportRead.Ready>(await newer).Snapshot.Import);
        Assert.Equal(2, _source.Reads);
        Assert.Null(_snapshots.RememberedFailure);
    }

    [Fact]
    public async Task TheSnapshotIsKeyedByTheImportItsTransactionRead()
    {
        // The read observed the first import; the build's transaction saw the second.
        _source.ImportRead = Second;

        var snapshot = Assert.IsType<RulesSupportRead.Ready>(await _snapshots.GetAsync(Cancellation)).Snapshot;

        Assert.Same(Second, snapshot.Import);
        _source.Latest = Second;
        Assert.Same(snapshot, Assert.IsType<RulesSupportRead.Ready>(await _snapshots.GetAsync(Cancellation)).Snapshot);
        Assert.Equal(1, _source.Reads);
    }

    [Fact]
    public async Task AFailureIsRememberedAgainstTheImportItsTransactionReadOrElseTheObservedOne()
    {
        _source.ImportRead = Second;
        _source.Failure = new InvalidOperationException("after the import");

        await _snapshots.GetAsync(Cancellation);
        Assert.Equal(Second.Id, _snapshots.RememberedFailure!.ImportId);

        // A build that fails before its transaction reads an import is remembered against the
        // import the read that started it observed.
        _source.ImportRead = null;
        _source.FailBeforeBegin = true;
        await _snapshots.GetAsync(Cancellation);
        Assert.Equal(2, _source.Reads);
        Assert.Equal((First.Id, 1), (_snapshots.RememberedFailure!.ImportId, _snapshots.RememberedFailure.Failures));
    }

    [Fact]
    public async Task ACancelledReadLeavesTheBuildRunning()
    {
        var gate = _source.GateNextRead();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var cancelled = _snapshots.GetAsync(cancellation.Token);
        await _source.WaitForReadsAsync(1);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Null(_snapshots.Current);
        gate.SetResult();

        var snapshot = Assert.IsType<RulesSupportRead.Ready>(await _snapshots.GetAsync(Cancellation)).Snapshot;
        Assert.Same(First, snapshot.Import);
        Assert.Equal(1, _source.Reads);
    }

    [Fact]
    public async Task AFailureIsAnsweredWithoutABuildUntilItsBackoffExpiresThenBacksOffFurtherAndResetsOnANewImport()
    {
        _source.Failure = new InvalidOperationException("broken");
        var failed = new RulesSupportRead.SupportUnavailable("snapshot_failed");

        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(1, _source.Reads);
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(1, _source.Reads);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(2, _source.Reads);
        Assert.Equal(2, _snapshots.RememberedFailure!.Failures);
        _clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(2, _source.Reads);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(3, _source.Reads);

        _source.Latest = Second;
        Assert.Equal(failed, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(4, _source.Reads);
        Assert.Equal((Second.Id, 1), (_snapshots.RememberedFailure!.ImportId, _snapshots.RememberedFailure.Failures));

        var events = _logs.Entries.Where(static entry => entry.EventId.Id == 1511).ToArray();
        Assert.Equal(
            [(1, 30.0), (2, 60.0), (3, 120.0), (1, 30.0)],
            events.Select(static entry => ((int)entry.Properties["failureCount"]!, (double)entry.Properties["backoffSeconds"]!)));
        Assert.All(events, static entry => Assert.Equal("snapshot_failed", entry.Properties["outcome"]));
        Assert.All(events, static entry => Assert.Equal("InvalidOperationException", entry.Properties["errorType"]));
        Assert.Equal(0, _invalidations.Calls);

        // A build that succeeds clears the remembered failure.
        _clock.Advance(TimeSpan.FromSeconds(30));
        _source.Failure = null;
        Assert.IsType<RulesSupportRead.Ready>(await _snapshots.GetAsync(Cancellation));
        Assert.Null(_snapshots.RememberedFailure);
    }

    [Fact]
    public void TheBackoffDoublesFromThirtySecondsToFifteenMinutes()
    {
        Assert.Equal(
            [30, 60, 120, 240, 480, 900, 900, 900],
            Enumerable.Range(1, 8).Select(static failures => RulesSupportSnapshots.Backoff(failures).TotalSeconds));
    }

    [Fact]
    public async Task APrivilegeDenialAnswersCatalogUnavailableAndInvalidatesReadiness()
    {
        _source.Failure = new PostgresException("permission denied", "ERROR", "ERROR", PostgresErrorCodes.InsufficientPrivilege);
        var denied = new RulesSupportRead.CatalogUnavailable(CatalogState.Incompatible, "catalog_privilege_denied");

        Assert.Equal(denied, await _snapshots.GetAsync(Cancellation));
        Assert.Equal(denied, await _snapshots.GetAsync(Cancellation));

        Assert.Equal(1, _source.Reads);
        Assert.Equal(1, _invalidations.Calls);
        Assert.Equal(denied, _snapshots.RememberedFailure!.Answer);
        var failure = Assert.Single(_logs.Entries, static entry => entry.EventId.Id == 1511);
        Assert.Equal(LogLevel.Error, failure.Level);
        Assert.Equal("catalog_unavailable", failure.Properties["outcome"]);
    }

    [Theory]
    [InlineData(CatalogSupportManifestAvailability.ManifestMissing, "manifest_missing")]
    [InlineData(CatalogSupportManifestAvailability.ManifestMalformed, "manifest_malformed")]
    [InlineData(CatalogSupportManifestAvailability.ManifestVersionMismatch, "manifest_version_mismatch")]
    public async Task AnUnavailableManifestAnswersItsReasonWithoutReadingTheCatalog(CatalogSupportManifestAvailability availability, string reason)
    {
        using var snapshots = Create(new InMemoryCatalogSupportManifest(SupportManifest.Unavailable, availability));

        Assert.Equal(new RulesSupportRead.SupportUnavailable(reason), await snapshots.GetAsync(Cancellation));
        Assert.Equal((0, 0), (_source.Observations, _source.Reads));
    }

    [Fact]
    public async Task AnUnreadableCatalogAnswersCatalogUnavailableAndRemembersNothing()
    {
        _source.Observation = new RulesSupportObservation.Unavailable(CatalogState.Absent, "catalog_absent");
        Assert.Equal(new RulesSupportRead.CatalogUnavailable(CatalogState.Absent, "catalog_absent"), await _snapshots.GetAsync(Cancellation));
        Assert.Equal(0, _source.Reads);

        // Readiness refusing the build's own read is not a failure either.
        _source.Observation = null;
        _source.ReadResult = new RulesSupportCardsRead.Unavailable(CatalogState.Incompatible, "catalog_shape_mismatch");
        Assert.Equal(
            new RulesSupportRead.CatalogUnavailable(CatalogState.Incompatible, "catalog_shape_mismatch"),
            await _snapshots.GetAsync(Cancellation));
        Assert.Null(_snapshots.RememberedFailure);
        Assert.Empty(_logs.Entries);
    }

    [Fact]
    public async Task StoppingCancelsTheBuildWithoutRecordingAFailure()
    {
        _source.GateNextRead();
        var waiting = _snapshots.GetAsync(Cancellation);
        await _source.WaitForReadsAsync(1);

        await _snapshots.StopBuildsAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        Assert.True(_source.ReadCancelled);
        Assert.Null(_snapshots.Current);
        Assert.Null(_snapshots.RememberedFailure);
        Assert.Empty(_logs.Entries);
    }

    [Fact]
    public async Task StoppingAgainAfterDisposalDoesNothing()
    {
        // A host run with RunAsync stops and disposes itself; its owner may then stop it again.
        await _snapshots.StopBuildsAsync();
        _snapshots.Dispose();

        await _snapshots.StopBuildsAsync();

        Assert.Equal((0, 0), (_source.Observations, _source.Reads));
    }

    [Fact]
    public async Task TheStartupBuildRunsOnlyWhenTheCatalogIsAvailable()
    {
        _source.Observation = new RulesSupportObservation.Observed(CatalogState.NotReady, First);
        await _snapshots.WarmAsync(Cancellation);
        Assert.Equal((1, 0), (_source.Observations, _source.Reads));

        _source.Observation = null;
        await _snapshots.WarmAsync(Cancellation);
        Assert.Equal((2, 1), (_source.Observations, _source.Reads));
        Assert.Same(First, _snapshots.Current!.Import);
    }

    [Fact]
    public void ImportsOrderAsTheLatestSuccessfulImportQueryRanksThem()
    {
        var unfinished = First with { Id = Guid.Parse("10000000-0000-0000-0000-0000000000a3"), FinishedAt = null };
        var sameFinishLaterInsert = First with { Id = Guid.Parse("10000000-0000-0000-0000-000000000001"), InsertedAt = First.InsertedAt.AddMinutes(1) };
        var sameTimesHigherId = First with { Id = Guid.Parse("10000000-0000-0000-0000-0000000000ff") };

        Assert.True(RulesSupportImport.Compare(Second, First) > 0);
        Assert.True(RulesSupportImport.Compare(unfinished, Second) > 0);
        Assert.True(RulesSupportImport.Compare(sameFinishLaterInsert, First) > 0);
        Assert.True(RulesSupportImport.Compare(sameTimesHigherId, First) > 0);
        Assert.True(RulesSupportImport.Compare(null, First) < 0);
        Assert.Equal(0, RulesSupportImport.Compare(null, null));
        Assert.Equal(0, RulesSupportImport.Compare(First, First with { }));
    }

    private RulesSupportSnapshots Create(ICatalogSupportManifest manifest) =>
        new(manifest, _source, _invalidations, _clock, _lifetime, _loggers.CreateLogger<RulesSupportSnapshots>());

    /// <summary>
    /// A facts stream that reports <see cref="ImportRead"/> (or <see cref="Latest"/>) as the
    /// import its transaction read and visits no card, optionally held at a gate after that read
    /// or failing just before or after it.
    /// </summary>
    internal sealed class ScriptedSource : IRulesSupportCardSource
    {
        private readonly Lock _gate = new();
        private TaskCompletionSource? _nextGate;
        private int _observations;
        private int _reads;
        private volatile bool _readCancelled;
        private volatile bool _cancelledReadEnded;

        public RulesSupportImport? Latest { get; set; }

        /// <summary>The import the build's transaction reads; <see cref="Latest"/> when null.</summary>
        public RulesSupportImport? ImportRead { get; set; }

        /// <summary>The observation to answer; an available catalog at <see cref="Latest"/> when null.</summary>
        public RulesSupportObservation? Observation { get; set; }

        public RulesSupportCardsRead? ReadResult { get; set; }

        public Exception? Failure { get; set; }

        public bool FailBeforeBegin { get; set; }

        /// <summary>Clears <see cref="Failure"/> once it has been thrown, so the next build succeeds.</summary>
        public bool FailOnce { get; set; }

        /// <summary>How long a cancelled read goes on before it ends, as a database read may.</summary>
        public TimeSpan CancelledReadLinger { get; set; }

        /// <summary>Whether a cancelled read has ended, after <see cref="CancelledReadLinger"/>.</summary>
        public bool CancelledReadEnded => _cancelledReadEnded;

        public int Observations => Volatile.Read(ref _observations);

        public int Reads => Volatile.Read(ref _reads);

        public bool ReadCancelled => _readCancelled;

        /// <summary>Holds the next read after it reports its import, until the gate is set or the build is cancelled.</summary>
        public TaskCompletionSource GateNextRead()
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate)
            {
                _nextGate = gate;
            }

            return gate;
        }

        public async Task WaitForReadsAsync(int reads)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (Reads < reads)
            {
                await Task.Delay(5, timeout.Token);
            }
        }

        public Task<RulesSupportObservation> ObserveAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _observations);
            return Task.FromResult(Observation ?? new RulesSupportObservation.Observed(CatalogState.Available, Latest));
        }

        public async Task<RulesSupportCardsRead> ReadAsync(IRulesSupportCardSink sink, CancellationToken cancellationToken)
        {
            TaskCompletionSource? gate;
            lock (_gate)
            {
                gate = _nextGate;
                _nextGate = null;
            }

            if (ReadResult is { } result)
            {
                Interlocked.Increment(ref _reads);
                return result;
            }

            if (FailBeforeBegin && Failure is { } early)
            {
                Interlocked.Increment(ref _reads);
                throw early;
            }

            sink.Begin(ImportRead ?? Latest, null);
            Interlocked.Increment(ref _reads);
            if (gate is not null)
            {
                try
                {
                    await gate.Task.WaitAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    _readCancelled = true;
                    await Task.Delay(CancelledReadLinger, CancellationToken.None);
                    _cancelledReadEnded = true;
                    throw;
                }
            }

            if (Failure is { } failure)
            {
                if (FailOnce)
                {
                    Failure = null;
                }

                throw failure;
            }

            return new RulesSupportCardsRead.Completed(0);
        }
    }
}
