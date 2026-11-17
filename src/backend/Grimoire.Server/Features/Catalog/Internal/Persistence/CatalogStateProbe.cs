using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;
using Microsoft.EntityFrameworkCore;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

internal sealed class LegacyCatalogObservationProbe(
    ILegacyCatalogShapeProbe shapeProbe,
    IDbContextFactory<LegacyCatalogDbContext> contextFactory) : ILegacyCatalogObservationProbe
{
    /// <summary>The import selection Phoenix treats as a full catalog.</summary>
    public const string FullCatalogSelection = "full_default_cards";

    public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        return (await ObserveReadinessAsync(cancellationToken)).State;
    }

    public async Task<LegacyCatalogObservation> ObserveReadinessAsync(
        CancellationToken cancellationToken)
    {
        var shape = await shapeProbe.InspectAsync(cancellationToken);

        if (shape.State == LegacyCatalogShapeState.Absent)
        {
            return NotObserved(FromShape(CatalogState.Absent, shape));
        }

        if (shape.State == LegacyCatalogShapeState.Incompatible)
        {
            return NotObserved(FromShape(CatalogState.Incompatible, shape));
        }

        try
        {
            await using var context = await contextFactory.CreateDbContextAsync(cancellationToken);

            // Phoenix's latest_successful_import/1: ORDER BY finished_at DESC,
            // inserted_at DESC. PostgreSQL sorts NULLs first under DESC, so a completed
            // import without finished_at outranks every timed one. The id is a
            // deterministic tiebreaker Phoenix does not have.
            var decisiveImport = await context.Imports
                .AsNoTracking()
                .Where(import =>
                    import.Game == "mtg" &&
                    import.Provider == "scryfall" &&
                    import.DatasetType == "default_cards" &&
                    import.Status == "completed")
                .OrderByDescending(import => import.FinishedAt == null)
                .ThenByDescending(import => import.FinishedAt)
                .ThenByDescending(import => import.InsertedAt)
                .ThenByDescending(import => import.Id)
                .Select(import => new { import.SetCount, import.Selection })
                .FirstOrDefaultAsync(cancellationToken);

            var generalReady = decisiveImport?.SetCount > 0;
            var commanderReady = generalReady &&
                string.Equals(decisiveImport!.Selection, FullCatalogSelection, StringComparison.Ordinal);

            var state = generalReady
                ? CompatibleResult(CatalogState.Available, "catalog_available", shape)
                : CompatibleResult(CatalogState.NotReady, "catalog_import_not_ready", shape);
            return new LegacyCatalogObservation(state, generalReady, commanderReady);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            return NotObserved(CatalogReadFailures.PrivilegeDenied(FromShape(CatalogState.Incompatible, shape)));
        }
        catch (Exception)
        {
            return NotObserved(new CatalogStateResult(
                CatalogState.Incompatible,
                CatalogStateResult.ProbeFailedReason,
                "connection",
                shape.ManifestVersion,
                shape.ExpectedFingerprint,
                shape.ObservedFingerprint,
                shape.ConnectionIdentityHash));
        }
    }

    private static LegacyCatalogObservation NotObserved(CatalogStateResult state)
    {
        return new LegacyCatalogObservation(state, GeneralReady: false, CommanderReady: false);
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

/// <summary>
/// The verification-gated catalog state, served from <see cref="CatalogReadiness"/>'s
/// short-lived cache.
/// </summary>
internal sealed class CatalogStateProbe(CatalogReadiness readiness) : ICatalogStateProbe
{
    public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        return await readiness.ObserveStateAsync(cancellationToken);
    }
}
