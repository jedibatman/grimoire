using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The target-owned catalog shape (design Decision 3): the six catalog tables and the
/// two extensions as the checked-in <c>CatalogShape.v3.json</c> records them. It reuses
/// the identity manifest's <c>pg_catalog</c> projection and canonical lines, so a
/// database matches only on exact set equality. Two forms are derived from one
/// manifest: v3 itself, and the Phoenix form (v3 without the target additions) that an
/// adopted database may be upgraded from. The three foreign keys to
/// <c>public.oban_jobs</c> belong to either form exactly when that table exists.
/// </summary>
internal static class CatalogShape
{
    /// <summary>The <c>target_shape_versions</c> key the catalog step stamps.</summary>
    public const string ShapeName = CatalogShapeVersion.ShapeName;

    private static readonly Lazy<CatalogShapeManifest> CurrentManifest = new(CatalogShapeManifest.Load);

    /// <summary>The manifest version the <c>catalog</c> shape row must name.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    internal static CatalogShapeManifest Manifest => CurrentManifest.Value;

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
    /// Projects the live shape through <paramref name="reader"/> and compares it with
    /// both forms. Every statement passes the read-only command policy.
    /// </summary>
    public static Task<CatalogShapeComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        bool obanJobsExists,
        CancellationToken cancellationToken) =>
        CompareAsync(reader, obanJobsExists, assumeExtensionsInstalled: false, cancellationToken);

    /// <param name="reader">The read-only executor.</param>
    /// <param name="obanJobsExists">Whether <c>public.oban_jobs</c> exists.</param>
    /// <param name="assumeExtensionsInstalled">
    /// Counts the manifest's extensions as installed in <c>public</c>, for a plan whose run
    /// installs any missing one before it compares again. A misplaced extension is refused
    /// before this comparison, so absence is the only extension difference it hides.
    /// </param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    public static async Task<CatalogShapeComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        bool obanJobsExists,
        bool assumeExtensionsInstalled,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var manifest = Manifest;
        var observed = await LegacyIdentityShapeProjection.ReadAsync(
            reader,
            manifest.Base.QualifiedTableNames,
            manifest.Base.ExtensionNames,
            cancellationToken);

        return Compare(manifest, observed, obanJobsExists, assumeExtensionsInstalled);
    }

    internal static CatalogShapeComparison Compare(
        CatalogShapeManifest manifest,
        LegacyIdentityShapeSnapshot observed,
        bool obanJobsExists,
        bool assumeExtensionsInstalled = false)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(observed);

        var observedLines = observed.CanonicalLines().ToHashSet(StringComparer.Ordinal);
        if (assumeExtensionsInstalled)
        {
            observedLines.UnionWith(
                new LegacyIdentityShapeSnapshot(manifest.Base.Extensions, [], [], [], [], [], [], []).CanonicalLines());
        }
        var current = Difference(manifest.CurrentLines(obanJobsExists), observedLines);
        var phoenix = Difference(manifest.PhoenixLines(obanJobsExists), observedLines);

        return new CatalogShapeComparison(
            MismatchedObjectClass(current),
            MismatchedObjectClass(phoenix),
            phoenix.Count < current.Count);
    }

    private static HashSet<string> Difference(IReadOnlySet<string> expected, IReadOnlySet<string> observed)
    {
        var difference = new HashSet<string>(expected, StringComparer.Ordinal);
        difference.SymmetricExceptWith(observed);
        return difference;
    }

    private static string? MismatchedObjectClass(HashSet<string> difference) =>
        difference.Count == 0
            ? null
            : LegacyIdentityShapeSnapshot.ObjectClasses.FirstOrDefault(objectClass =>
                    difference.Any(line => line.StartsWith(objectClass + '|', StringComparison.Ordinal)))
                ?? "unknown";
}

/// <summary>
/// The outcome of comparing a live catalog shape with both forms. Each mismatch is null
/// on a match, or the first differing object class (a fixed token) otherwise.
/// <see cref="CloserToPhoenix"/> is true when fewer lines differ from the Phoenix form
/// than from v3, so an adopted database one change away from Phoenix is refused for that
/// change rather than for every target addition it lacks.
/// </summary>
internal sealed record CatalogShapeComparison(
    string? CurrentMismatch,
    string? PhoenixMismatch,
    bool CloserToPhoenix)
{
    public bool MatchesCurrent => CurrentMismatch is null;

    public bool MatchesPhoenix => PhoenixMismatch is null;

    /// <summary>The mismatch against the closer form, for a database that may be either.</summary>
    public string? ClosestMismatch => CloserToPhoenix ? PhoenixMismatch : CurrentMismatch;
}

/// <summary>
/// The parsed v3 manifest. <see cref="Base"/> is v3 without the optional
/// <c>oban_jobs</c> foreign keys; <see cref="TargetAdditions"/> lists the elements v3 adds
/// to the Phoenix shape, each of which also appears in <see cref="Base"/>.
/// </summary>
internal sealed class CatalogShapeManifest
{
    private const string ResourceSuffix = ".CatalogShape.v3.json";

    private CatalogShapeManifest(
        string version,
        LegacyIdentityShapeSnapshot baseShape,
        IReadOnlyList<ConstraintShape> obanForeignKeys,
        LegacyIdentityShapeSnapshot targetAdditions)
    {
        Version = version;
        Base = baseShape;
        ObanForeignKeys = obanForeignKeys;
        TargetAdditions = targetAdditions;

        var baseLines = baseShape.CanonicalLines().ToHashSet(StringComparer.Ordinal);
        var obanLines = ObanSnapshot(obanForeignKeys).CanonicalLines();
        var additionLines = targetAdditions.CanonicalLines();

        _current = baseLines.ToHashSet(StringComparer.Ordinal);
        _currentWithOban = [.. baseLines, .. obanLines];
        _phoenix = baseLines.Except(additionLines, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        _phoenixWithOban = [.. _phoenix, .. obanLines];
    }

    private readonly HashSet<string> _current;
    private readonly HashSet<string> _currentWithOban;
    private readonly HashSet<string> _phoenix;
    private readonly HashSet<string> _phoenixWithOban;

    public string Version { get; }

    public LegacyIdentityShapeSnapshot Base { get; }

    public IReadOnlyList<ConstraintShape> ObanForeignKeys { get; }

    public LegacyIdentityShapeSnapshot TargetAdditions { get; }

    public IReadOnlySet<string> CurrentLines(bool obanJobsExists) =>
        obanJobsExists ? _currentWithOban : _current;

    public IReadOnlySet<string> PhoenixLines(bool obanJobsExists) =>
        obanJobsExists ? _phoenixWithOban : _phoenix;

    public static CatalogShapeManifest Load()
    {
        var assembly = typeof(CatalogShapeManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The catalog shape manifest is missing.");

        return Parse(stream);
    }

    internal static CatalogShapeManifest Parse(Stream stream)
    {
        var document = JsonSerializer.Deserialize<ManifestDocument>(
            stream,
            LegacyIdentityShapeSnapshot.JsonOptions)
            ?? throw new InvalidOperationException("The catalog shape manifest is empty.");

        var baseShape = new LegacyIdentityShapeSnapshot(
            document.Extensions,
            document.Tables,
            document.Columns,
            document.Indexes,
            document.Constraints,
            [],
            [],
            []);
        var additions = new LegacyIdentityShapeSnapshot(
            [],
            [],
            document.TargetAdditions.Columns,
            document.TargetAdditions.Indexes,
            document.TargetAdditions.Constraints,
            [],
            [],
            []);
        var baseLines = baseShape.CanonicalLines();
        var obanLines = ObanSnapshot(document.ObanForeignKeys).CanonicalLines();

        if (!document.Version.Equals(CatalogShapeVersion.ManifestVersion, StringComparison.Ordinal) ||
            baseShape.Extensions.Count != 2 ||
            !baseShape.QualifiedTableNames.SequenceEqual(CatalogShape.QualifiedTableNames, StringComparer.Ordinal) ||
            baseShape.Columns.Count == 0 ||
            document.ObanForeignKeys.Count != 3 ||
            document.ObanForeignKeys.Any(static key =>
                key.Type != "f" || key.ReferencedSchema != "public" || key.ReferencedTable != "oban_jobs") ||
            !baseShape.ElementsBelongToDeclaredTables() ||
            !ObanSnapshot(document.ObanForeignKeys).ConstraintsBelongTo(baseShape.Tables) ||
            baseLines.Count != baseLines.Distinct(StringComparer.Ordinal).Count() ||
            additions.CanonicalLines().Count == 0 ||
            !additions.CanonicalLines().All(line => baseLines.Contains(line, StringComparer.Ordinal)) ||
            obanLines.Any(line => baseLines.Contains(line, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException("The catalog shape manifest is invalid.");
        }

        return new CatalogShapeManifest(
            document.Version,
            baseShape,
            document.ObanForeignKeys,
            additions);
    }

    private static LegacyIdentityShapeSnapshot ObanSnapshot(IReadOnlyList<ConstraintShape> keys) =>
        new([], [], [], [], keys, [], [], []);

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public required List<ExtensionShape> Extensions { get; init; }

        public required List<TableShape> Tables { get; init; }

        public required List<ColumnShape> Columns { get; init; }

        public required List<IndexShape> Indexes { get; init; }

        public required List<ConstraintShape> Constraints { get; init; }

        public required List<ConstraintShape> ObanForeignKeys { get; init; }

        public required AdditionsDocument TargetAdditions { get; init; }
    }

    private sealed class AdditionsDocument
    {
        public required List<ColumnShape> Columns { get; init; }

        public required List<IndexShape> Indexes { get; init; }

        public required List<ConstraintShape> Constraints { get; init; }
    }
}

internal static class CatalogShapeSnapshotExtensions
{
    /// <summary>True when every constraint in <paramref name="snapshot"/> belongs to one of <paramref name="tables"/>.</summary>
    public static bool ConstraintsBelongTo(
        this LegacyIdentityShapeSnapshot snapshot,
        IReadOnlyList<TableShape> tables)
    {
        var names = tables.Select(static table => $"{table.Schema}.{table.Name}").ToHashSet(StringComparer.Ordinal);
        return snapshot.Constraints.All(element => names.Contains($"{element.Schema}.{element.Table}"));
    }
}
