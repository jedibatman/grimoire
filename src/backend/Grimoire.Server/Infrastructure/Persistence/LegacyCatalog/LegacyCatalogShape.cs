using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Grimoire.Server.Infrastructure.Persistence.LegacyCatalog;

public static class LegacyCatalogShape
{
    private static readonly Lazy<LegacyCatalogShapeManifest> CurrentManifest =
        new(LegacyCatalogShapeManifest.Load);

    /// <summary>Gets the version the embedded manifest declares, such as <c>v2</c>.</summary>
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
    private const string ResourcePrefix = ".LegacyCatalogShape.";
    private const string ResourceExtension = ".json";
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private LegacyCatalogShapeManifest(
        string version,
        IReadOnlyList<ColumnExpectation> columns,
        IReadOnlyList<KeyExpectation> primaryKeys,
        IReadOnlyList<IndexExpectation> indexes,
        IReadOnlyList<ForeignKeyExpectation> foreignKeys,
        IReadOnlyList<ExtensionExpectation> extensions,
        IReadOnlyList<FunctionExpectation> functions)
    {
        Version = version;
        Columns = columns;
        PrimaryKeys = primaryKeys;
        Indexes = indexes;
        ForeignKeys = foreignKeys;
        Extensions = extensions;
        Functions = functions;
        Fingerprint = ComputeFingerprint(CanonicalLines());
    }

    public string Version { get; }

    public string Fingerprint { get; }

    public IReadOnlyList<ColumnExpectation> Columns { get; }

    public IReadOnlyList<KeyExpectation> PrimaryKeys { get; }

    public IReadOnlyList<IndexExpectation> Indexes { get; }

    public IReadOnlyList<ForeignKeyExpectation> ForeignKeys { get; }

    /// <summary>The extensions catalog reads call, each pinned to its schema.</summary>
    public IReadOnlyList<ExtensionExpectation> Extensions { get; }

    /// <summary>
    /// The extension functions catalog reads call. They are privilege requirements, not
    /// fingerprinted shape: the extension lines already pin where they live.
    /// </summary>
    public IReadOnlyList<FunctionExpectation> Functions { get; }

    public IReadOnlySet<string> TableNames => Columns
        .Select(static column => column.Table)
        .ToHashSet(StringComparer.Ordinal);

    public IReadOnlySet<string> QualifiedTableNames => Columns
        .Select(static column => $"{column.Schema}.{column.Table}")
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>Every schema that holds a manifest table or extension.</summary>
    public IReadOnlySet<string> SchemaNames => Columns
        .Select(static column => column.Schema)
        .Concat(Extensions.Select(static extension => extension.Schema))
        .ToHashSet(StringComparer.Ordinal);

    public static LegacyCatalogShapeManifest Load()
    {
        var assembly = typeof(LegacyCatalogShapeManifest).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .Single(static name =>
                name.Contains(ResourcePrefix, StringComparison.Ordinal) &&
                name.EndsWith(ResourceExtension, StringComparison.Ordinal));

        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The legacy catalog shape manifest is missing.");
        var document = JsonSerializer.Deserialize<ManifestDocument>(
            stream,
            ManifestJsonOptions)
            ?? throw new InvalidOperationException("The legacy catalog shape manifest is empty.");

        // The version comes from the manifest itself, and the resource name must agree
        // with it, so a renamed file cannot carry another version's content.
        if (!IsVersionToken(document.Version) ||
            !resourceName.EndsWith(
                $"{ResourcePrefix}{document.Version}{ResourceExtension}",
                StringComparison.Ordinal) ||
            document.Columns.Count == 0 ||
            document.PrimaryKeys.Count == 0 ||
            document.Extensions.Count == 0 ||
            document.Functions.Count == 0 ||
            !document.Functions.All(function =>
                document.Extensions.Any(extension =>
                    extension.Schema.Equals(function.Schema, StringComparison.Ordinal))))
        {
            throw new InvalidOperationException("The legacy catalog shape manifest is invalid.");
        }

        return new LegacyCatalogShapeManifest(
            document.Version,
            document.Columns,
            document.PrimaryKeys,
            document.Indexes,
            document.ForeignKeys,
            document.Extensions,
            document.Functions);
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

    /// <summary>The canonical line for one extension: its name and schema, never its version.</summary>
    public static string ExtensionLine(string name, string schema)
    {
        return string.Join('|', "extension", name, schema);
    }

    private static bool IsVersionToken(string? version)
    {
        return version is { Length: > 1 } &&
               version[0] == 'v' &&
               version.Skip(1).All(char.IsAsciiDigit);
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

        foreach (var extension in Extensions)
        {
            yield return ExtensionLine(extension.Name, extension.Schema);
        }
    }

    private sealed class ManifestDocument
    {
        public required string Version { get; init; }

        public required List<ColumnExpectation> Columns { get; init; }

        public required List<KeyExpectation> PrimaryKeys { get; init; }

        public required List<IndexExpectation> Indexes { get; init; }

        public required List<ForeignKeyExpectation> ForeignKeys { get; init; }

        public required List<ExtensionExpectation> Extensions { get; init; }

        public required List<FunctionExpectation> Functions { get; init; }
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

internal sealed record ExtensionExpectation(
    string Name,
    string Schema);

/// <summary>
/// One extension function catalog reads call. The probe resolves it through
/// <c>pg_proc</c> by schema, name, and <c>Arguments</c> (comma-separated
/// <c>format_type</c> names), which needs no schema USAGE. <see cref="Signature"/> is the
/// matching schema-qualified <c>regprocedure</c> text that grants and reports use.
/// </summary>
internal sealed record FunctionExpectation(
    string Schema,
    string Name,
    string Arguments)
{
    public string Signature => $"{Schema}.{Name}({Arguments})";
}
