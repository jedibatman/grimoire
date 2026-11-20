using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// Derives the catalog state from the target database alone (design Decision 4), with
/// no cache: the <c>catalog</c> shape-version row, then the readiness gate (the marker
/// matched this server and database), and only then Phoenix's decisive-import rule on
/// the catalog tables.
/// </summary>
internal interface ICatalogObservationProbe
{
    Task<CatalogObservation> ObserveAsync(CancellationToken cancellationToken);
}

/// <summary>
/// One observation plus Phoenix's two readiness facts about the decisive completed
/// import (<c>catalog_ready?</c> and <c>mtg_commander_catalog_ready?</c>). Both are false
/// unless the state is <see cref="CatalogState.Available"/>.
/// </summary>
internal sealed record CatalogObservation(
    CatalogStateResult State,
    bool GeneralReady,
    bool CommanderReady);

internal sealed class CatalogObservationProbe(
    IDbContextFactory<CatalogDbContext> catalogContexts,
    IDbContextFactory<PlatformDbContext> platformContexts,
    ITargetReadinessGate gate) : ICatalogObservationProbe
{
    /// <summary>The import selection Phoenix treats as a full catalog.</summary>
    public const string FullCatalogSelection = "full_default_cards";

    public const string AvailableReason = "catalog_available";
    public const string NotReadyReason = "catalog_import_not_ready";
    public const string ShapeAbsentReason = "catalog_shape_absent";
    public const string ShapeIncompatibleReason = "catalog_shape_incompatible";
    public const string MarkerUnverifiedReason = "catalog_marker_unverified";

    public const string ShapeVersionObjectClass = "shape_version";
    public const string MarkerObjectClass = "marker";
    public const string ConnectionObjectClass = "connection";

    public async Task<CatalogObservation> ObserveAsync(CancellationToken cancellationToken)
    {
        var expected = CatalogShape.ManifestVersion;
        string? observed = null;

        try
        {
            observed = await ReadShapeVersionAsync(cancellationToken);
            if (observed is null)
            {
                return NotAvailable(new CatalogStateResult(
                    CatalogState.Absent,
                    ShapeAbsentReason,
                    ShapeVersionObjectClass,
                    expected,
                    null));
            }

            if (!string.Equals(observed, expected, StringComparison.Ordinal))
            {
                return NotAvailable(new CatalogStateResult(
                    CatalogState.Incompatible,
                    ShapeIncompatibleReason,
                    ShapeVersionObjectClass,
                    expected,
                    observed));
            }

            if (!gate.IsOpen)
            {
                return NotAvailable(new CatalogStateResult(
                    CatalogState.Incompatible,
                    MarkerUnverifiedReason,
                    MarkerObjectClass,
                    expected,
                    observed));
            }

            await using var context = await catalogContexts.CreateDbContextAsync(cancellationToken);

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

            return generalReady
                ? new CatalogObservation(
                    new CatalogStateResult(CatalogState.Available, AvailableReason, null, expected, observed),
                    GeneralReady: true,
                    commanderReady)
                : NotAvailable(new CatalogStateResult(
                    CatalogState.NotReady,
                    NotReadyReason,
                    null,
                    expected,
                    observed));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (CatalogReadFailures.IsPrivilegeDenied(exception))
        {
            return NotAvailable(CatalogReadFailures.PrivilegeDenied(expected, observed));
        }
        catch (Exception)
        {
            return NotAvailable(new CatalogStateResult(
                CatalogState.Incompatible,
                CatalogStateResult.ProbeFailedReason,
                ConnectionObjectClass,
                expected,
                observed));
        }
    }

    /// <summary>
    /// The version the <c>catalog</c> row names, or null when there is no row or no
    /// shape-version table yet (platform migrations have not created it).
    /// </summary>
    private async Task<string?> ReadShapeVersionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
            return await context.TargetShapeVersions
                .AsNoTracking()
                .Where(version => version.Shape == CatalogShape.ShapeName)
                .Select(version => version.ManifestVersion)
                .FirstOrDefaultAsync(cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return null;
        }
    }

    private static CatalogObservation NotAvailable(CatalogStateResult state)
    {
        return new CatalogObservation(state, GeneralReady: false, CommanderReady: false);
    }
}

/// <summary>The catalog state, served from <see cref="CatalogReadiness"/>'s short-lived cache.</summary>
internal sealed class CatalogStateProbe(CatalogReadiness readiness) : ICatalogStateProbe
{
    public async Task<CatalogStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        return await readiness.ObserveStateAsync(cancellationToken);
    }
}
