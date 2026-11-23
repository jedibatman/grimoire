using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// Derives the collection state from the target database alone (design Decision 2), with
/// no cache: the <c>collection</c> shape row must name v1, the <c>catalog</c> shape row
/// must name the catalog manifest this build expects (because <c>cards</c> references
/// <c>catalog_prints</c> and valuation reads it), and the readiness gate must be open (the
/// marker matched this server and database). Catalog import readiness is not consulted.
/// </summary>
internal interface ICollectionStateProbe
{
    Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken);
}

internal sealed class CollectionStateProbe(
    IDbContextFactory<PlatformDbContext> platformContexts,
    ITargetReadinessGate gate) : ICollectionStateProbe
{
    public const string AvailableReason = "collection_available";
    public const string ShapeAbsentReason = "collection_shape_absent";
    public const string ShapeIncompatibleReason = "collection_shape_incompatible";
    public const string CatalogShapeIncompatibleReason = "collection_catalog_shape_incompatible";
    public const string MarkerUnverifiedReason = "collection_marker_unverified";
    public const string ProbeFailedReason = "collection_probe_failed";

    public async Task<CollectionStateResult> ObserveAsync(CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, string> versions;
        try
        {
            versions = await ReadShapeVersionsAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return new CollectionStateResult(CollectionState.Incompatible, ProbeFailedReason);
        }

        if (!versions.TryGetValue(CollectionShape.ShapeName, out var collection))
        {
            return new CollectionStateResult(CollectionState.Absent, ShapeAbsentReason);
        }

        if (!string.Equals(collection, CollectionShape.ManifestVersion, StringComparison.Ordinal))
        {
            return new CollectionStateResult(CollectionState.Incompatible, ShapeIncompatibleReason);
        }

        if (!versions.TryGetValue(CatalogShapeVersion.ShapeName, out var catalog) ||
            !string.Equals(catalog, CatalogShapeVersion.ManifestVersion, StringComparison.Ordinal))
        {
            return new CollectionStateResult(CollectionState.Incompatible, CatalogShapeIncompatibleReason);
        }

        return gate.IsOpen
            ? new CollectionStateResult(CollectionState.Available, AvailableReason)
            : new CollectionStateResult(CollectionState.Incompatible, MarkerUnverifiedReason);
    }

    /// <summary>
    /// The versions the <c>collection</c> and <c>catalog</c> rows name; empty when there is
    /// no shape-version table yet (platform migrations have not created it).
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ReadShapeVersionsAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var context = await platformContexts.CreateDbContextAsync(cancellationToken);
            return await context.TargetShapeVersions
                .AsNoTracking()
                .Where(version =>
                    version.Shape == CollectionShape.ShapeName ||
                    version.Shape == CatalogShapeVersion.ShapeName)
                .ToDictionaryAsync(
                    static version => version.Shape,
                    static version => version.ManifestVersion,
                    StringComparer.Ordinal,
                    cancellationToken);
        }
        catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
