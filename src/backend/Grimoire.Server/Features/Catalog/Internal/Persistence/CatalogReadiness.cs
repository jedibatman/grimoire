using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The catalog's readiness: the legacy observation (required shape, extensions,
/// privileges, and Phoenix's decisive-import rule) gated by the target's inspection
/// record for the same connection.
/// </summary>
/// <remarks>
/// Every outcome, refusals included, is cached for <see cref="CacheLifetime"/> on the
/// injected <see cref="TimeProvider"/>. The cache key is the configured connection
/// identity plus the verification row, which is read on every call (one primary-key
/// lookup), so an <c>inspect-legacy</c> run takes effect on the next request instead
/// of after expiry. A read refused with <c>42501</c> calls <see cref="Invalidate"/>.
/// Each invalidation advances a generation, and an observation stores its outcome only
/// when no invalidation happened while it ran, so an observation that started before a
/// refusal cannot write back the outcome the refusal just dropped.
/// </remarks>
internal sealed class CatalogReadiness(
    ILegacyCatalogObservationProbe observationProbe,
    ILegacyCatalogConnectionProvider connectionProvider,
    IDbContextFactory<PlatformDbContext> platformContextFactory,
    TimeProvider timeProvider) : ICatalogReadiness, ICatalogReadinessInvalidation
{
    public static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(5);

    private const string VerificationRequiredReason = "legacy_catalog_verification_required";

    private readonly Lock _gate = new();
    private CacheEntry? _entry;
    private long _generation;

    public async ValueTask<CatalogReadinessSnapshot> GetAsync(CancellationToken cancellationToken)
    {
        return (await GetEntryAsync(cancellationToken)).Snapshot;
    }

    /// <summary>The full gated state, for the state probe, diagnostics, and readers.</summary>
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

        var verification = await ReadVerificationAsync(cancellationToken);
        var key = new CacheKey(connectionProvider.ConnectionIdentityHash, verification);
        var now = timeProvider.GetUtcNow();

        if (cached is not null &&
            cached.Key == key &&
            now >= cached.ObservedAt &&
            now - cached.ObservedAt < CacheLifetime)
        {
            return cached;
        }

        var observation = await observationProbe.ObserveReadinessAsync(cancellationToken);
        var state = Gate(observation.State, verification);
        var entry = new CacheEntry(
            key,
            now,
            state,
            new CatalogReadinessSnapshot(
                state.State,
                state.Reason,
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

    private async Task<VerificationKey> ReadVerificationAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var platformContext = await platformContextFactory
                .CreateDbContextAsync(cancellationToken);
            var verification = await platformContext.LegacyCatalogVerifications
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == LegacyCatalogVerification.SingletonId,
                    cancellationToken);

            return verification is null
                ? VerificationKey.None
                : new VerificationKey(
                    VerificationKeyKind.Recorded,
                    verification.ManifestVersion,
                    verification.Fingerprint,
                    verification.ConnectionIdentityHash,
                    verification.VerifiedAtUtc);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return VerificationKey.Unreadable;
        }
    }

    private static CatalogStateResult Gate(
        CatalogStateResult observation,
        VerificationKey verification)
    {
        if (observation.State != CatalogState.Available)
        {
            return observation;
        }

        return VerificationMatches(verification, observation)
            ? observation
            : observation with
            {
                State = CatalogState.Incompatible,
                Reason = VerificationRequiredReason,
                ObjectClass = "verification"
            };
    }

    private static bool VerificationMatches(
        VerificationKey verification,
        CatalogStateResult observation)
    {
        return verification.Kind == VerificationKeyKind.Recorded &&
               observation.ConnectionIdentityHash is not null &&
               observation.ObservedFingerprint is not null &&
               observation.ExpectedFingerprint.Equals(
                   observation.ObservedFingerprint,
                   StringComparison.Ordinal) &&
               string.Equals(
                   verification.ManifestVersion,
                   observation.ManifestVersion,
                   StringComparison.Ordinal) &&
               string.Equals(
                   verification.Fingerprint,
                   observation.ExpectedFingerprint,
                   StringComparison.Ordinal) &&
               string.Equals(
                   verification.ConnectionIdentityHash,
                   observation.ConnectionIdentityHash,
                   StringComparison.Ordinal);
    }

    private enum VerificationKeyKind
    {
        None,
        Unreadable,
        Recorded
    }

    private sealed record VerificationKey(
        VerificationKeyKind Kind,
        string? ManifestVersion,
        string? Fingerprint,
        string? ConnectionIdentityHash,
        DateTimeOffset? VerifiedAtUtc)
    {
        public static readonly VerificationKey None =
            new(VerificationKeyKind.None, null, null, null, null);

        public static readonly VerificationKey Unreadable =
            new(VerificationKeyKind.Unreadable, null, null, null, null);
    }

    private sealed record CacheKey(string? ConnectionIdentityHash, VerificationKey Verification);

    private sealed record CacheEntry(
        CacheKey Key,
        DateTimeOffset ObservedAt,
        CatalogStateResult State,
        CatalogReadinessSnapshot Snapshot);
}
