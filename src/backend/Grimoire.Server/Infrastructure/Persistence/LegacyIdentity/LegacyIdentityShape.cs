using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// The adopted identity shape: <c>public.users</c>, <c>public.external_identities</c>,
/// and the <c>citext</c> extension, as the checked-in <c>LegacyIdentityShape.v1.json</c>
/// records them. Unlike the catalog probe, a database matches only on exact set
/// equality between its <c>pg_catalog</c> projection and the manifest.
/// </summary>
public static class LegacyIdentityShape
{
    private static readonly Lazy<LegacyIdentityShapeManifest> CurrentManifest =
        new(LegacyIdentityShapeManifest.Load);

    /// <summary>The manifest version a target-database marker records.</summary>
    public static string ManifestVersion => CurrentManifest.Value.Version;

    /// <summary>
    /// Gets the lowercase SHA-256 digest of the manifest's ordinally sorted canonical
    /// lines joined with LF characters and no terminal LF.
    /// </summary>
    public static string ExpectedFingerprint => CurrentManifest.Value.Fingerprint;

    internal static LegacyIdentityShapeManifest Manifest => CurrentManifest.Value;

    /// <summary>
    /// Projects the live shape through <paramref name="reader"/>, which checks every
    /// statement against the read-only command policy, and compares it with the
    /// manifest. The projection renders expressions with the session's search path;
    /// no v1 expression names an object outside <c>pg_catalog</c>.
    /// </summary>
    internal static async Task<LegacyIdentityShapeComparison> CompareAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var manifest = Manifest;
        var observed = await LegacyIdentityShapeProjection.ReadAsync(
            reader,
            manifest.Shape.QualifiedTableNames,
            manifest.Shape.ExtensionNames,
            cancellationToken);

        return Compare(manifest, observed);
    }

    internal static LegacyIdentityShapeComparison Compare(
        LegacyIdentityShapeManifest manifest,
        LegacyIdentityShapeSnapshot observed)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(observed);

        var expectedLines = manifest.Shape.CanonicalLines().ToHashSet(StringComparer.Ordinal);
        var observedLines = observed.CanonicalLines();
        var difference = new HashSet<string>(expectedLines, StringComparer.Ordinal);
        difference.SymmetricExceptWith(observedLines);

        var mismatchedObjectClass = LegacyIdentityShapeSnapshot.ObjectClasses
            .FirstOrDefault(objectClass => difference.Any(line =>
                line.StartsWith(objectClass + '|', StringComparison.Ordinal)));

        return new LegacyIdentityShapeComparison(
            difference.Count == 0,
            difference.Count == 0 ? null : mismatchedObjectClass ?? "unknown",
            manifest.Version,
            manifest.Fingerprint,
            LegacyIdentityShapeSnapshot.ComputeFingerprint(observedLines));
    }
}

/// <summary>
/// The outcome of comparing a live identity shape with the manifest. Every member is
/// a fixed object-class token, a manifest version, or a SHA-256 digest; none carries
/// row data, a name, or a connection string.
/// </summary>
public sealed record LegacyIdentityShapeComparison(
    bool Matches,
    string? MismatchedObjectClass,
    string ManifestVersion,
    string ExpectedFingerprint,
    string ObservedFingerprint);

internal sealed class LegacyIdentityShapeManifest
{
    private const string ResourceSuffix = ".LegacyIdentityShape.v1.json";

    private LegacyIdentityShapeManifest(string version, LegacyIdentityShapeSnapshot shape)
    {
        Version = version;
        Shape = shape;
        Fingerprint = LegacyIdentityShapeSnapshot.ComputeFingerprint(shape.CanonicalLines());
    }

    public string Version { get; }

    public string Fingerprint { get; }

    public LegacyIdentityShapeSnapshot Shape { get; }

    public static LegacyIdentityShapeManifest Load()
    {
        var assembly = typeof(LegacyIdentityShapeManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The legacy identity shape manifest is missing.");
        var document = JsonSerializer.Deserialize<ManifestDocument>(
            stream,
            LegacyIdentityShapeSnapshot.JsonOptions)
            ?? throw new InvalidOperationException("The legacy identity shape manifest is empty.");

        var shape = new LegacyIdentityShapeSnapshot(
            document.Extensions,
            document.Tables,
            document.Columns,
            document.Indexes,
            document.Constraints,
            document.Triggers,
            document.Rules,
            document.Policies);

        if (!document.Version.Equals("v1", StringComparison.Ordinal) ||
            shape.Extensions.Count == 0 ||
            shape.Tables.Count == 0 ||
            shape.Columns.Count == 0 ||
            !shape.ElementsBelongToDeclaredTables() ||
            shape.CanonicalLines().Count !=
                shape.CanonicalLines().Distinct(StringComparer.Ordinal).Count())
        {
            throw new InvalidOperationException("The legacy identity shape manifest is invalid.");
        }

        return new LegacyIdentityShapeManifest(document.Version, shape);
    }

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public required List<ExtensionShape> Extensions { get; init; }

        public required List<TableShape> Tables { get; init; }

        public required List<ColumnShape> Columns { get; init; }

        public required List<IndexShape> Indexes { get; init; }

        public required List<ConstraintShape> Constraints { get; init; }

        public required List<TriggerShape> Triggers { get; init; }

        public required List<RuleShape> Rules { get; init; }

        public required List<PolicyShape> Policies { get; init; }
    }
}

/// <summary>
/// One complete identity shape, from the manifest or from a live projection. Each
/// element becomes one canonical line: its object class, a <c>|</c>, and the element
/// serialized as camel-case JSON. Order is irrelevant; lines are compared as sets and
/// sorted ordinally before hashing.
/// </summary>
internal sealed record LegacyIdentityShapeSnapshot(
    IReadOnlyList<ExtensionShape> Extensions,
    IReadOnlyList<TableShape> Tables,
    IReadOnlyList<ColumnShape> Columns,
    IReadOnlyList<IndexShape> Indexes,
    IReadOnlyList<ConstraintShape> Constraints,
    IReadOnlyList<TriggerShape> Triggers,
    IReadOnlyList<RuleShape> Rules,
    IReadOnlyList<PolicyShape> Policies)
{
    /// <summary>Object classes in the order a mismatch reports them.</summary>
    public static readonly IReadOnlyList<string> ObjectClasses =
    [
        "extension",
        "table",
        "column",
        "index",
        "constraint",
        "trigger",
        "rule",
        "policy"
    ];

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<string> QualifiedTableNames => Tables
        .Select(static table => $"{table.Schema}.{table.Name}")
        .Order(StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyList<string> ExtensionNames => Extensions
        .Select(static extension => extension.Name)
        .Order(StringComparer.Ordinal)
        .ToArray();

    public IReadOnlyList<string> CanonicalLines()
    {
        return
        [
            .. Extensions.Select(static element => Line("extension", element)),
            .. Tables.Select(static element => Line("table", element)),
            .. Columns.Select(static element => Line("column", element)),
            .. Indexes.Select(static element => Line("index", element)),
            .. Constraints.Select(static element => Line("constraint", element)),
            .. Triggers.Select(static element => Line("trigger", element)),
            .. Rules.Select(static element => Line("rule", element)),
            .. Policies.Select(static element => Line("policy", element))
        ];
    }

    public bool ElementsBelongToDeclaredTables()
    {
        var tables = QualifiedTableNames.ToHashSet(StringComparer.Ordinal);

        return Columns.All(element => tables.Contains($"{element.Schema}.{element.Table}")) &&
               Indexes.All(element => tables.Contains($"{element.Schema}.{element.Table}")) &&
               Constraints.All(element => tables.Contains($"{element.Schema}.{element.Table}")) &&
               Triggers.All(element => tables.Contains($"{element.Schema}.{element.Table}")) &&
               Rules.All(element => tables.Contains($"{element.Schema}.{element.Table}")) &&
               Policies.All(element => tables.Contains($"{element.Schema}.{element.Table}"));
    }

    public static string ComputeFingerprint(IEnumerable<string> canonicalLines)
    {
        ArgumentNullException.ThrowIfNull(canonicalLines);

        var canonical = string.Join('\n', canonicalLines.Order(StringComparer.Ordinal));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private static string Line<T>(string objectClass, T element)
    {
        return $"{objectClass}|{JsonSerializer.Serialize(element, JsonOptions)}";
    }
}
