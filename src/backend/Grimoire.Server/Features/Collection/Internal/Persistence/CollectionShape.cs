using System.Text.Json;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The target-owned collection shape (design Decision 2): <c>public.cards</c> exactly as
/// Phoenix's migrations leave it, as the checked-in <c>CollectionShape.v1.json</c> records
/// it. It reuses the identity manifest's <c>pg_catalog</c> projection and canonical lines,
/// so a database matches only on exact set equality, names included. The created and
/// adopted shapes are the same, so there is one form and no upgrade.
/// </summary>
internal static class CollectionShape
{
    /// <summary>The <c>target_shape_versions</c> key the collection step stamps.</summary>
    public const string ShapeName = "collection";

    /// <summary>The one table, schema-qualified.</summary>
    public const string QualifiedTableName = "public.cards";

    private static readonly Lazy<CollectionShapeManifest> CurrentManifest = new(CollectionShapeManifest.Load);

    /// <summary>The manifest version the <c>collection</c> shape row must name.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    internal static CollectionShapeManifest Manifest => CurrentManifest.Value;

    /// <summary>
    /// Projects the live shape through <paramref name="reader"/> and answers the first
    /// differing object class, or null on an exact match. Every statement passes the
    /// read-only command policy.
    /// </summary>
    public static async Task<string?> MismatchAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var observed = await LegacyIdentityShapeProjection.ReadAsync(
            reader,
            [QualifiedTableName],
            [],
            cancellationToken);

        return Mismatch(Manifest, observed);
    }

    internal static string? Mismatch(CollectionShapeManifest manifest, LegacyIdentityShapeSnapshot observed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(observed);

        var difference = new HashSet<string>(manifest.Lines, StringComparer.Ordinal);
        difference.SymmetricExceptWith(observed.CanonicalLines());
        return difference.Count == 0
            ? null
            : LegacyIdentityShapeSnapshot.ObjectClasses.FirstOrDefault(objectClass =>
                    difference.Any(line => line.StartsWith(objectClass + '|', StringComparison.Ordinal)))
                ?? "unknown";
    }
}

/// <summary>The parsed v1 manifest.</summary>
internal sealed class CollectionShapeManifest
{
    private const string ResourceSuffix = ".CollectionShape.v1.json";

    private CollectionShapeManifest(string version, LegacyIdentityShapeSnapshot shape)
    {
        Version = version;
        Shape = shape;
        Lines = shape.CanonicalLines().ToHashSet(StringComparer.Ordinal);
    }

    public string Version { get; }

    public LegacyIdentityShapeSnapshot Shape { get; }

    public IReadOnlySet<string> Lines { get; }

    public static CollectionShapeManifest Load()
    {
        var assembly = typeof(CollectionShapeManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The collection shape manifest is missing.");

        return Parse(stream);
    }

    internal static CollectionShapeManifest Parse(Stream stream)
    {
        var document = JsonSerializer.Deserialize<ManifestDocument>(
            stream,
            LegacyIdentityShapeSnapshot.JsonOptions)
            ?? throw new InvalidOperationException("The collection shape manifest is empty.");

        var shape = new LegacyIdentityShapeSnapshot(
            [],
            document.Tables,
            document.Columns,
            document.Indexes,
            document.Constraints,
            [],
            [],
            []);
        var lines = shape.CanonicalLines();

        if (!document.Version.Equals("v1", StringComparison.Ordinal) ||
            !shape.QualifiedTableNames.SequenceEqual([CollectionShape.QualifiedTableName], StringComparer.Ordinal) ||
            shape.Columns.Count == 0 ||
            !shape.ElementsBelongToDeclaredTables() ||
            lines.Count != lines.Distinct(StringComparer.Ordinal).Count())
        {
            throw new InvalidOperationException("The collection shape manifest is invalid.");
        }

        return new CollectionShapeManifest(document.Version, shape);
    }

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public required List<TableShape> Tables { get; init; }

        public required List<ColumnShape> Columns { get; init; }

        public required List<IndexShape> Indexes { get; init; }

        public required List<ConstraintShape> Constraints { get; init; }
    }
}
