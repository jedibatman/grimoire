using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class LegacyCatalogObservationProbe(
    ILegacyCatalogShapeProbe shapeProbe,
    IDbContextFactory<LegacyCatalogDbContext> contextFactory) : ILegacyCatalogObservationProbe
{
    public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        var shape = await shapeProbe.InspectAsync(cancellationToken);

        if (shape.State == LegacyCatalogShapeState.Absent)
        {
            return FromShape(CatalogState.Absent, shape);
        }

        if (shape.State == LegacyCatalogShapeState.Incompatible)
        {
            return FromShape(CatalogState.Incompatible, shape);
        }

        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);
            var latestCompletedImport = await context.Imports
                .AsNoTracking()
                .Where(import =>
                    import.Game == "mtg" &&
                    import.Provider == "scryfall" &&
                    import.DatasetType == "default_cards" &&
                    import.Status == "completed")
                .OrderBy(import => import.FinishedAt == null)
                .ThenByDescending(import => import.FinishedAt)
                .ThenByDescending(import => import.InsertedAt)
                .ThenByDescending(import => import.Id)
                .Select(import => new { import.SetCount })
                .FirstOrDefaultAsync(cancellationToken);

            return latestCompletedImport?.SetCount > 0
                ? CompatibleResult(
                    CatalogState.Available,
                    "catalog_available",
                    shape)
                : CompatibleResult(
                    CatalogState.NotReady,
                    "catalog_import_not_ready",
                    shape);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new CatalogStateResult(
                CatalogState.Incompatible,
                CatalogStateResult.ProbeFailedReason,
                "connection",
                shape.ManifestVersion,
                shape.ExpectedFingerprint,
                shape.ObservedFingerprint,
                shape.ConnectionIdentityHash);
        }
    }

    private static CatalogStateResult FromShape(
        CatalogState state,
        LegacyCatalogShapeResult shape)
    {
        return new CatalogStateResult(
            state,
            shape.Reason,
            shape.ObjectClass,
            shape.ManifestVersion,
            shape.ExpectedFingerprint,
            shape.ObservedFingerprint,
            shape.ConnectionIdentityHash);
    }

    private static CatalogStateResult CompatibleResult(
        CatalogState state,
        string reason,
        LegacyCatalogShapeResult shape)
    {
        return new CatalogStateResult(
            state,
            reason,
            null,
            shape.ManifestVersion,
            shape.ExpectedFingerprint,
            shape.ObservedFingerprint,
            shape.ConnectionIdentityHash);
    }
}

internal sealed class CatalogStateProbe(
    ILegacyCatalogObservationProbe observationProbe,
    IDbContextFactory<PlatformDbContext> platformContextFactory) : ICatalogStateProbe
{
    public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        var observation = await observationProbe.ObserveAsync(cancellationToken);

        if (observation.State != CatalogState.Available)
        {
            return observation;
        }

        try
        {
            await using var platformContext = await platformContextFactory
                .CreateDbContextAsync(cancellationToken);
            var verification = await platformContext.LegacyCatalogVerifications
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item => item.Id == LegacyCatalogVerification.SingletonId,
                    cancellationToken);

            return VerificationMatches(verification, observation)
                ? observation
                : VerificationRequired(observation);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return VerificationRequired(observation);
        }
    }

    private static bool VerificationMatches(
        LegacyCatalogVerification? verification,
        CatalogStateResult observation)
    {
        return verification is not null &&
               observation.ConnectionIdentityHash is not null &&
               observation.ObservedFingerprint is not null &&
               observation.ExpectedFingerprint.Equals(
                   observation.ObservedFingerprint,
                   StringComparison.Ordinal) &&
               verification.ManifestVersion.Equals(
                   observation.ManifestVersion,
                   StringComparison.Ordinal) &&
               verification.Fingerprint.Equals(
                   observation.ExpectedFingerprint,
                   StringComparison.Ordinal) &&
               verification.ConnectionIdentityHash.Equals(
                   observation.ConnectionIdentityHash,
                   StringComparison.Ordinal);
    }

    private static CatalogStateResult VerificationRequired(CatalogStateResult observation)
    {
        return observation with
        {
            State = CatalogState.Incompatible,
            Reason = "legacy_catalog_verification_required",
            ObjectClass = "verification"
        };
    }
}
