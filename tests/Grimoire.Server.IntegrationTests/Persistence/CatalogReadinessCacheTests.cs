using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// Database-free checks of the readiness cache: its lifetime, and its invalidation,
/// where an observation that started before <see cref="CatalogReadiness.Invalidate"/>
/// must not write its outcome back over the invalidation.
/// </summary>
public sealed class CatalogReadinessCacheTests
{
    private static readonly DateTimeOffset ClockStart =
        new(2026, 11, 17, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AnObservationInFlightDuringInvalidateDoesNotRepopulateTheCache()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new GatedObservationProbe();
        var readiness = new CatalogReadiness(probe, new ManualTimeProvider(ClockStart));

        var inFlight = readiness.GetAsync(cancellationToken).AsTask();
        await probe.FirstCallStarted.Task.WaitAsync(cancellationToken);
        readiness.Invalidate();
        probe.ReleaseFirstCall();
        Assert.Equal(CatalogState.Available, (await inFlight).State);

        // The in-flight outcome was not stored, so this call observes again.
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(2, probe.Calls);

        // With no invalidation in between, that outcome was stored: a cache hit.
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task InvalidateDropsAStoredOutcome()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new GatedObservationProbe();
        probe.ReleaseFirstCall();
        var readiness = new CatalogReadiness(probe, new ManualTimeProvider(ClockStart));

        await readiness.GetAsync(cancellationToken);
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(1, probe.Calls);

        readiness.Invalidate();
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task AStoredOutcomeExpiresAfterTheCacheLifetime()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new GatedObservationProbe();
        probe.ReleaseFirstCall();
        var clock = new ManualTimeProvider(ClockStart);
        var readiness = new CatalogReadiness(probe, clock);

        await readiness.GetAsync(cancellationToken);
        clock.Advance(CatalogReadiness.CacheLifetime - TimeSpan.FromMilliseconds(1));
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(1, probe.Calls);

        clock.Advance(TimeSpan.FromMilliseconds(1));
        var snapshot = await readiness.GetAsync(cancellationToken);
        Assert.Equal(2, probe.Calls);
        Assert.True(snapshot.GeneralReady);
        Assert.True(snapshot.CommanderReady);
        Assert.Equal(CatalogObservationProbe.AvailableReason, snapshot.Reason);
    }

    /// <summary>The first observation waits for the test; later ones answer at once.</summary>
    private sealed class GatedObservationProbe : ICatalogObservationProbe
    {
        private readonly TaskCompletionSource _firstCallRelease =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _calls;

        public TaskCompletionSource FirstCallStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        public void ReleaseFirstCall() => _firstCallRelease.TrySetResult();

        public async Task<CatalogObservation> ObserveAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstCallStarted.TrySetResult();
                await _firstCallRelease.Task.WaitAsync(cancellationToken);
            }

            return new CatalogObservation(
                new CatalogStateResult(
                    CatalogState.Available,
                    CatalogObservationProbe.AvailableReason,
                    null,
                    "v3",
                    "v3"),
                GeneralReady: true,
                CommanderReady: true);
        }
    }
}
