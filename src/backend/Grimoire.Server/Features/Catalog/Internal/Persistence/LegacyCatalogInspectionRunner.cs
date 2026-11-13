using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Diagnostics;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class LegacyCatalogInspectionRunner(
    ILegacyCatalogObservationProbe observationProbe,
    IDbContextFactory<PlatformDbContext> platformContextFactory,
    TimeProvider timeProvider,
    ILogger<LegacyCatalogInspectionRunner> logger) : ILegacyCatalogInspectionRunner
{
    public async Task<CatalogInspectionResult> RunAsync(CancellationToken cancellationToken)
    {
        var state = await observationProbe.ObserveAsync(cancellationToken);
        var shapeCompatible = state.State is CatalogState.Available or CatalogState.NotReady;

        await using var platformContext = await platformContextFactory
            .CreateDbContextAsync(cancellationToken);

        if (!shapeCompatible)
        {
            await ClearMatchingVerificationAsync(
                platformContext,
                state.ConnectionIdentityHash,
                cancellationToken);

            TargetDiagnosticEvents.LegacyInspectionRefused(
                logger,
                state.ManifestVersion,
                ToToken(state.State),
                state.ConnectionIdentityHash,
                state.ObjectClass ?? "none",
                state.Reason);

            return ToInspectionResult(state, false);
        }

        var connectionIdentityHash = state.ConnectionIdentityHash
            ?? throw new InvalidOperationException(
                "A compatible legacy catalog must have a connection identity.");
        var verification = await platformContext.LegacyCatalogVerifications
            .SingleOrDefaultAsync(
                item => item.Id == LegacyCatalogVerification.SingletonId,
                cancellationToken);

        if (verification is null)
        {
            platformContext.LegacyCatalogVerifications.Add(
                LegacyCatalogVerification.Create(
                    state.ManifestVersion,
                    state.ExpectedFingerprint,
                    connectionIdentityHash,
                    timeProvider.GetUtcNow()));
        }
        else
        {
            verification.Record(
                state.ManifestVersion,
                state.ExpectedFingerprint,
                connectionIdentityHash,
                timeProvider.GetUtcNow());
        }

        await platformContext.SaveChangesAsync(cancellationToken);

        TargetDiagnosticEvents.LegacyInspectionRecorded(
            logger,
            state.ManifestVersion,
            ToToken(state.State),
            state.ConnectionIdentityHash);

        return ToInspectionResult(state, true);
    }

    private static async Task ClearMatchingVerificationAsync(
        PlatformDbContext context,
        string? connectionIdentityHash,
        CancellationToken cancellationToken)
    {
        if (connectionIdentityHash is null)
        {
            return;
        }

        var verification = await context.LegacyCatalogVerifications
            .SingleOrDefaultAsync(
                item =>
                    item.Id == LegacyCatalogVerification.SingletonId &&
                    item.ConnectionIdentityHash == connectionIdentityHash,
                cancellationToken);

        if (verification is null)
        {
            return;
        }

        context.LegacyCatalogVerifications.Remove(verification);
        await context.SaveChangesAsync(cancellationToken);
    }

    private static CatalogInspectionResult ToInspectionResult(
        CatalogStateResult state,
        bool verificationRecorded)
    {
        return new CatalogInspectionResult(
            state.State,
            verificationRecorded,
            state.Reason,
            state.ObjectClass,
            state.ManifestVersion,
            state.ExpectedFingerprint,
            state.ObservedFingerprint,
            state.ConnectionIdentityHash);
    }

    private static string ToToken(CatalogState state)
    {
        return state switch
        {
            CatalogState.Available => "available",
            CatalogState.Absent => "absent",
            CatalogState.Incompatible => "incompatible",
            CatalogState.NotReady => "not_ready",
            _ => "incompatible"
        };
    }
}
