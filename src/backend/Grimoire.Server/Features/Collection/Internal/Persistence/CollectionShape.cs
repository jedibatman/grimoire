using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The collection shape: <c>public.cards</c> as the checked-in
/// <c>CollectionShape.v1.json</c> records it. A database matches only on exact set
/// equality between its <c>pg_catalog</c> projection and the manifest, names included.
/// </summary>
internal static class CollectionShape
{
    /// <summary>The <c>shape_versions</c> key the collection step stamps.</summary>
    public const string ShapeName = "collection";

    /// <summary>The one table, schema-qualified.</summary>
    public const string QualifiedTableName = "public.cards";

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>collection</c> shape row must name.</summary>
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
        var manifest = SchemaManifest.Load(".CollectionShape.v1.json");
        if (!manifest.Version.Equals("v1", StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual([QualifiedTableName], StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The collection shape manifest is invalid.");
        }

        return manifest;
    }
}
