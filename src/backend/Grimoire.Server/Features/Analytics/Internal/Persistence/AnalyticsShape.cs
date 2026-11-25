using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The analytics shape: the snapshot header, snapshot position, and product event tables as
/// the checked-in <c>AnalyticsShape.v1.json</c> records them. A database matches only on
/// exact set equality between its <c>pg_catalog</c> projection and the manifest, names
/// included.
/// </summary>
internal static class AnalyticsShape
{
    /// <summary>The <c>shape_versions</c> key the analytics step stamps.</summary>
    public const string ShapeName = "analytics";

    public const string Snapshots = "public.collection_value_snapshots";
    public const string SnapshotPositions = "public.collection_value_snapshot_positions";
    public const string ProductEvents = "public.product_events";

    /// <summary>The three tables, schema-qualified, in ordinal order.</summary>
    public static IReadOnlyList<string> QualifiedTableNames { get; } =
        [.. new[] { Snapshots, SnapshotPositions, ProductEvents }.Order(StringComparer.Ordinal)];

    /// <summary>The three tables as fact-check ownership registrations.</summary>
    public static IReadOnlyList<OwnedTable> OwnedTables { get; } =
        [.. QualifiedTableNames.Select(static name => new OwnedTable("public", name["public.".Length..]))];

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>analytics</c> shape row must name.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    internal static SchemaManifest Manifest => CurrentManifest.Value;

    /// <summary>
    /// Projects the live shape through <paramref name="reader"/> and answers the first
    /// differing object class, or null on an exact match. Every statement passes the
    /// read-only command policy.
    /// </summary>
    public static async Task<string?> MismatchAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        var comparison = await Manifest.CompareAsync(reader, cancellationToken);
        return comparison.MismatchedObjectClass;
    }

    private static SchemaManifest Load()
    {
        var manifest = SchemaManifest.Load(".AnalyticsShape.v1.json");
        if (!manifest.Version.Equals("v1", StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(QualifiedTableNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The analytics shape manifest is invalid.");
        }

        return manifest;
    }
}
