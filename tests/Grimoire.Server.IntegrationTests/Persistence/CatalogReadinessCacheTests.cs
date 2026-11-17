using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.IntegrationTests.Persistence;

/// <summary>
/// Database-free checks of the readiness cache's invalidation: an observation that
/// started before <see cref="CatalogReadiness.Invalidate"/> must not write its outcome
/// back over the invalidation.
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
        var readiness = CreateReadiness(probe);

        var inFlight = readiness.GetAsync(cancellationToken).AsTask();
        await probe.FirstCallStarted.Task.WaitAsync(cancellationToken);
        readiness.Invalidate();
        probe.ReleaseFirstCall();
        Assert.Equal(CatalogState.Incompatible, (await inFlight).State);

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
        var readiness = CreateReadiness(probe);

        await readiness.GetAsync(cancellationToken);
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(1, probe.Calls);

        readiness.Invalidate();
        await readiness.GetAsync(cancellationToken);
        Assert.Equal(2, probe.Calls);
    }

    private static CatalogReadiness CreateReadiness(ILegacyCatalogObservationProbe probe)
    {
        return new CatalogReadiness(
            probe,
            new FixedConnectionProvider(),
            new UnavailablePlatformContextFactory(),
            new ManualTimeProvider(ClockStart));
    }

    /// <summary>The first observation waits for the test; later ones answer at once.</summary>
    private sealed class GatedObservationProbe : ILegacyCatalogObservationProbe
    {
        private readonly TaskCompletionSource _firstCallRelease =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        private int _calls;

        public TaskCompletionSource FirstCallStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        public void ReleaseFirstCall() => _firstCallRelease.TrySetResult();

        public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
        {
            return (await ObserveReadinessAsync(cancellationToken)).State;
        }

        public async Task<LegacyCatalogObservation> ObserveReadinessAsync(
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstCallStarted.TrySetResult();
                await _firstCallRelease.Task.WaitAsync(cancellationToken);
            }

            return new LegacyCatalogObservation(
                new CatalogStateResult(
                    CatalogState.Available,
                    "catalog_available",
                    null,
                    LegacyCatalogShape.ManifestVersion,
                    LegacyCatalogShape.ExpectedFingerprint,
                    LegacyCatalogShape.ExpectedFingerprint,
                    "connection-identity"),
                GeneralReady: true,
                CommanderReady: true);
        }
    }

    private sealed class FixedConnectionProvider : ILegacyCatalogConnectionProvider
    {
        public bool IsConfigured => true;

        public string? ConnectionIdentityHash => "connection-identity";

        public NpgsqlDataSource? DataSource => null;

        public NpgsqlDataSource GetRequiredDataSource() =>
            throw new InvalidOperationException("No legacy connection in this test.");
    }

    /// <summary>The verification row is unreadable, which readiness keys and gates on.</summary>
    private sealed class UnavailablePlatformContextFactory : IDbContextFactory<PlatformDbContext>
    {
        public PlatformDbContext CreateDbContext() =>
            throw new InvalidOperationException("No platform database in this test.");
    }
}
