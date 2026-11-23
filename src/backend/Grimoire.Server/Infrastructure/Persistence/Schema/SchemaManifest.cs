using System.Text.Json;

namespace Grimoire.Server.Infrastructure.Persistence.Schema;

/// <summary>
/// A checked-in shape manifest: a version and the exact set of elements a feature's
/// tables must have. A database matches only on exact set equality between its
/// <c>pg_catalog</c> projection and the manifest, names included.
/// </summary>
internal sealed class SchemaManifest
{
    private SchemaManifest(string version, SchemaSnapshot shape)
    {
        Version = version;
        Shape = shape;
        Lines = shape.CanonicalLines().ToHashSet(StringComparer.Ordinal);
        Fingerprint = SchemaSnapshot.ComputeFingerprint(Lines);
    }

    public string Version { get; }

    public SchemaSnapshot Shape { get; }

    public IReadOnlySet<string> Lines { get; }

    /// <summary>
    /// The lowercase SHA-256 digest of the manifest's ordinally sorted canonical lines
    /// joined with LF characters and no terminal LF.
    /// </summary>
    public string Fingerprint { get; }

    /// <summary>Loads the manifest embedded in this assembly whose name ends with <paramref name="resourceSuffix"/>.</summary>
    public static SchemaManifest Load(string resourceSuffix)
    {
        var assembly = typeof(SchemaManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(resourceSuffix, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("A schema manifest is missing.");

        return Parse(stream);
    }

    /// <summary>
    /// Parses a manifest document. Extensions, triggers, rules, and policies may be
    /// omitted; every other section is required. A manifest with no table or column, an
    /// element outside its declared tables, or a duplicate element is invalid.
    /// </summary>
    public static SchemaManifest Parse(Stream stream)
    {
        var document = JsonSerializer.Deserialize<ManifestDocument>(stream, SchemaSnapshot.JsonOptions)
            ?? throw new InvalidOperationException("A schema manifest is empty.");

        var shape = new SchemaSnapshot(
            document.Extensions,
            document.Tables,
            document.Columns,
            document.Indexes,
            document.Constraints,
            document.Triggers,
            document.Rules,
            document.Policies);
        var lines = shape.CanonicalLines();

        if (string.IsNullOrWhiteSpace(document.Version) ||
            shape.Tables.Count == 0 ||
            shape.Columns.Count == 0 ||
            !shape.ElementsBelongToDeclaredTables() ||
            lines.Count != lines.Distinct(StringComparer.Ordinal).Count())
        {
            throw new InvalidOperationException("A schema manifest is invalid.");
        }

        return new SchemaManifest(document.Version, shape);
    }

    /// <summary>
    /// Projects the manifest's tables and extensions through <paramref name="reader"/>,
    /// which checks every statement against the read-only command policy, and compares
    /// them with the manifest.
    /// </summary>
    public async Task<SchemaComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken,
        bool assumeExtensionsInstalled = false)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var observed = await SchemaProjection.ReadAsync(
            reader,
            Shape.QualifiedTableNames,
            Shape.ExtensionNames,
            cancellationToken);

        return Compare(observed, assumeExtensionsInstalled);
    }

    /// <param name="observed">The live projection.</param>
    /// <param name="assumeExtensionsInstalled">
    /// Counts the manifest's extensions as installed, for a step that installs any missing
    /// one before it compares again.
    /// </param>
    public SchemaComparison Compare(SchemaSnapshot observed, bool assumeExtensionsInstalled = false)
    {
        ArgumentNullException.ThrowIfNull(observed);

        var observedLines = observed.CanonicalLines().ToHashSet(StringComparer.Ordinal);
        if (assumeExtensionsInstalled)
        {
            observedLines.UnionWith(
                new SchemaSnapshot(Shape.Extensions, [], [], [], [], [], [], []).CanonicalLines());
        }

        var difference = new HashSet<string>(Lines, StringComparer.Ordinal);
        difference.SymmetricExceptWith(observedLines);

        var mismatchedObjectClass = difference.Count == 0
            ? null
            : SchemaSnapshot.ObjectClasses.FirstOrDefault(objectClass =>
                    difference.Any(line => line.StartsWith(objectClass + '|', StringComparison.Ordinal)))
                ?? "unknown";

        return new SchemaComparison(
            mismatchedObjectClass,
            Version,
            Fingerprint,
            SchemaSnapshot.ComputeFingerprint(observedLines));
    }

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public List<ExtensionShape> Extensions { get; init; } = [];

        public required List<TableShape> Tables { get; init; }

        public required List<ColumnShape> Columns { get; init; }

        public required List<IndexShape> Indexes { get; init; }

        public required List<ConstraintShape> Constraints { get; init; }

        public List<TriggerShape> Triggers { get; init; } = [];

        public List<RuleShape> Rules { get; init; } = [];

        public List<PolicyShape> Policies { get; init; } = [];
    }
}
