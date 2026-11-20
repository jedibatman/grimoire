using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The catalog's readiness: <see cref="ICatalogObservationProbe"/>'s target-database
/// observation, cached for <see cref="CacheLifetime"/> on the injected
/// <see cref="TimeProvider"/>.
/// </summary>
/// <remarks>
/// Every outcome, refusals included, is cached, so a <c>migrate</c> run that stamps or
/// changes the <c>catalog</c> shape row takes effect within one lifetime. A read refused
/// with <c>42501</c> calls <see cref="Invalidate"/>. Each invalidation advances a
/// generation, and an observation stores its outcome only when no invalidation happened
/// while it ran, so an observation that started before a refusal cannot write back the
/// outcome the refusal just dropped.
/// </remarks>
internal sealed class CatalogReadiness(
    ICatalogObservationProbe observationProbe,
    TimeProvider timeProvider) : ICatalogReadiness, ICatalogReadinessInvalidation
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(5);

    private readonly Lock _gate = new();
    private CacheEntry? _entry;
    private long _generation;

    public async ValueTask<CatalogReadinessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        return (await GetEntryAsync(cancellationToken)).Snapshot;
    }

    /// <summary>The full state, for the state probe, diagnostics, and readers.</summary>
    public async ValueTask<CatalogStateResult> ObserveStateAsync(CancellationToken cancellationToken)
    {
        return (await GetEntryAsync(cancellationToken)).State;
    }

    /// <summary>Drops the cached outcome so the next call observes again.</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _generation++;
            _entry = null;
        }
    }

    private async ValueTask<CacheEntry> GetEntryAsync(CancellationToken cancellationToken)
    {
        long generation;
        CacheEntry? cached;
        lock (_gate)
        {
            generation = _generation;
            cached = _entry;
        }

        var now = timeProvider.GetUtcNow();
        if (cached is not null &&
            now >= cached.ObservedAt &&
            now - cached.ObservedAt < CacheLifetime)
        {
            return cached;
        }

        var observation = await observationProbe.ObserveAsync(cancellationToken);
        var entry = new CacheEntry(
            now,
            observation.State,
            new CatalogReadinessSnapshot(
                observation.State.State,
                observation.State.Reason,
                observation.GeneralReady,
                observation.CommanderReady));
        lock (_gate)
        {
            if (_generation == generation)
            {
                _entry = entry;
            }
        }

        return entry;
    }

    private sealed record CacheEntry(
        DateTimeOffset ObservedAt,
        CatalogStateResult State,
        CatalogReadinessSnapshot Snapshot);
}
