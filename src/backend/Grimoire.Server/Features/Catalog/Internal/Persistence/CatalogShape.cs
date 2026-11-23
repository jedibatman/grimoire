using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The catalog shape: the six catalog tables and the two extensions as the checked-in
/// <c>CatalogShape.v1.json</c> records them. A database matches only on exact set
/// equality between its <c>pg_catalog</c> projection and the manifest.
/// </summary>
internal static class CatalogShape
{
    /// <summary>The <c>shape_versions</c> key the catalog step stamps.</summary>
    public const string ShapeName = CatalogShapeVersion.ShapeName;

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>catalog</c> shape row must name.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    internal static SchemaManifest Manifest => CurrentManifest.Value;

    /// <summary>
    /// The six tables, schema-qualified, in ordinal order. The manifest must declare
    /// exactly these, so registrations need not load it.
    /// </summary>
    public static IReadOnlyList<string> QualifiedTableNames { get; } =
    [
        "public.catalog_imports",
        "public.catalog_oracle_cards",
        "public.catalog_pricing_refreshes",
        "public.catalog_prints",
        "public.catalog_refresh_signal_evaluations",
        "public.catalog_sets"
    ];

    /// <summary>
    /// Projects the live shape through <paramref name="reader"/> and compares it with the
    /// manifest. Every statement passes the read-only command policy.
    /// </summary>
    /// <param name="reader">The read-only executor.</param>
    /// <param name="assumeExtensionsInstalled">
    /// Counts the manifest's extensions as installed in <c>public</c>, for a plan whose run
    /// installs any missing one before it compares again. A misplaced extension is refused
    /// before this comparison, so absence is the only extension difference it hides.
    /// </param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static Task<SchemaComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        bool assumeExtensionsInstalled,
        CancellationToken cancellationToken)
    {
        return Manifest.CompareAsync(reader, cancellationToken, assumeExtensionsInstalled);
    }

    private static SchemaManifest Load()
    {
        var manifest = SchemaManifest.Load(".CatalogShape.v1.json");
        if (!manifest.Version.Equals(CatalogShapeVersion.ManifestVersion, StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 2 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(QualifiedTableNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The catalog shape manifest is invalid.");
        }

        return manifest;
    }
}
