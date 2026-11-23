using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Grimoire.Server.Infrastructure.Persistence.Schema;

/// <summary>
/// One complete shape, from a manifest or from a live projection. Each element becomes
/// one canonical line: its object class, a <c>|</c>, and the element serialized as
/// camel-case JSON. Order is irrelevant; lines are compared as sets and sorted ordinally
/// before hashing.
/// </summary>
internal sealed record SchemaSnapshot(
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
