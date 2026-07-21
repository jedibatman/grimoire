using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public static class LegacyCatalogShape
{
    private static readonly Lazy<LegacyCatalogShapeManifest> CurrentManifest =
        new(LegacyCatalogShapeManifest.Load);

    public static string ManifestVersion => CurrentManifest.Value.Version;

    /// <summary>
    /// Gets the lowercase SHA-256 digest of ordinally sorted canonical requirement lines
    /// joined with LF characters and no terminal LF.
    /// </summary>
    public static string ExpectedFingerprint => CurrentManifest.Value.Fingerprint;

    internal static LegacyCatalogShapeManifest Manifest => CurrentManifest.Value;
}

internal sealed class LegacyCatalogShapeManifest
{
    private const string ResourceSuffix = ".LegacyCatalogShape.v1.json";
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private LegacyCatalogShapeManifest(
        string version,
        IReadOnlyList<ColumnExpectation> columns,
        IReadOnlyList<KeyExpectation> primaryKeys,
        IReadOnlyList<IndexExpectation> indexes,
        IReadOnlyList<ForeignKeyExpectation> foreignKeys)
    {
        Version = version;
        Columns = columns;
        PrimaryKeys = primaryKeys;
        Indexes = indexes;
        ForeignKeys = foreignKeys;
        Fingerprint = ComputeFingerprint(CanonicalLines());
    }

    public string Version { get; }

    public string Fingerprint { get; }

    public IReadOnlyList<ColumnExpectation> Columns { get; }

    public IReadOnlyList<KeyExpectation> PrimaryKeys { get; }

    public IReadOnlyList<IndexExpectation> Indexes { get; }

    public IReadOnlyList<ForeignKeyExpectation> ForeignKeys { get; }

    public IReadOnlySet<string> TableNames => Columns
        .Select(static column => column.Table)
        .ToHashSet(StringComparer.Ordinal);

    public IReadOnlySet<string> QualifiedTableNames => Columns
        .Select(static column => $"{column.Schema}.{column.Table}")
        .ToHashSet(StringComparer.Ordinal);

    public static LegacyCatalogShapeManifest Load()
    {
        var assembly = typeof(LegacyCatalogShapeManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(name => name.EndsWith(ResourceSuffix, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The legacy catalog shape manifest is missing.");
        var document = JsonSerializer.Deserialize<ManifestDocument>(
            stream,
            ManifestJsonOptions)
            ?? throw new InvalidOperationException("The legacy catalog shape manifest is empty.");

        if (!document.Version.Equals("v1", StringComparison.Ordinal) ||
            document.Columns.Count == 0 ||
            document.PrimaryKeys.Count == 0)
        {
            throw new InvalidOperationException("The legacy catalog shape manifest is invalid.");
        }

        return new LegacyCatalogShapeManifest(
            document.Version,
            document.Columns,
            document.PrimaryKeys,
            document.Indexes,
            document.ForeignKeys);
    }

    public static string ComputeFingerprint(IEnumerable<string> canonicalLines)
    {
        ArgumentNullException.ThrowIfNull(canonicalLines);

        var canonical = string.Join(
            '\n',
            canonicalLines.Order(StringComparer.Ordinal));

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical)))
            .ToLowerInvariant();
    }

    private IEnumerable<string> CanonicalLines()
    {
        foreach (var column in Columns)
        {
            yield return string.Join(
                '|',
                "column",
                column.Schema,
                column.Table,
                column.Name,
                column.StoreType,
                column.Nullable ? "nullable" : "not-null");
        }

        foreach (var key in PrimaryKeys)
        {
            yield return string.Join(
                '|',
                "primary-key",
                key.Schema,
                key.Table,
                string.Join(',', key.Columns),
                "unique",
                "valid",
                "ready",
                "live");
        }

        foreach (var index in Indexes)
        {
            yield return string.Join(
                '|',
                "index",
                index.Schema,
                index.Table,
                index.Method,
                string.Join(',', index.Columns),
                string.Join(',', index.OperatorClasses),
                index.Unique ? "unique" : "non-unique",
                index.Valid ? "valid" : "invalid",
                index.Ready ? "ready" : "not-ready",
                index.Live ? "live" : "not-live");
        }

        foreach (var foreignKey in ForeignKeys)
        {
            yield return string.Join(
                '|',
                "foreign-key",
                foreignKey.Schema,
                foreignKey.Table,
                string.Join(',', foreignKey.Columns),
                foreignKey.PrincipalSchema,
                foreignKey.PrincipalTable,
                string.Join(',', foreignKey.PrincipalColumns),
                foreignKey.OnDelete);
        }
    }

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public required List<ColumnExpectation> Columns { get; init; }

        public required List<KeyExpectation> PrimaryKeys { get; init; }

        public required List<IndexExpectation> Indexes { get; init; }

        public required List<ForeignKeyExpectation> ForeignKeys { get; init; }
    }
}

internal sealed record ColumnExpectation(
    string Schema,
    string Table,
    string Name,
    string StoreType,
    bool Nullable);

internal sealed record KeyExpectation(
    string Schema,
    string Table,
    IReadOnlyList<string> Columns);

internal sealed record IndexExpectation(
    string Schema,
    string Table,
    string Method,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string> OperatorClasses,
    bool Unique,
    bool Valid,
    bool Ready,
    bool Live);

internal sealed record ForeignKeyExpectation(
    string Schema,
    string Table,
    IReadOnlyList<string> Columns,
    string PrincipalSchema,
    string PrincipalTable,
    IReadOnlyList<string> PrincipalColumns,
    string OnDelete);
