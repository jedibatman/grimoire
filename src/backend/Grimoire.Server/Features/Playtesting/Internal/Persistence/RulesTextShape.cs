using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The rules text shape: <c>public.mtg_rule_texts</c> as the checked-in
/// <c>RulesTextShape.v1.json</c> records it. A database matches only on exact set equality
/// between its <c>pg_catalog</c> projection and the manifest, names included. It is a shape of
/// its own, beside the rules shape, so a database whose ruleset tables predate it gains the
/// table without any change to <c>RulesShape.v1.json</c>.
/// </summary>
internal static class RulesTextShape
{
    /// <summary>The <c>shape_versions</c> key the rules text step stamps.</summary>
    public const string ShapeName = "rules_text";

    /// <summary>The manifest version as the rules text shape events carry it.</summary>
    public const int ManifestVersionNumber = 1;

    public const string RuleTexts = "public.mtg_rule_texts";

    /// <summary>The one table, schema-qualified.</summary>
    public static IReadOnlyList<string> QualifiedTableNames { get; } = [RuleTexts];

    /// <summary>The one table as a fact-check ownership registration.</summary>
    public static IReadOnlyList<OwnedTable> OwnedTables { get; } =
        [.. QualifiedTableNames.Select(static name => new OwnedTable("public", name["public.".Length..]))];

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>rules_text</c> shape row must name.</summary>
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
        var manifest = SchemaManifest.Load(".RulesTextShape.v1.json");
        if (!manifest.Version.Equals("v1", StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(QualifiedTableNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The rules text shape manifest is invalid.");
        }

        return manifest;
    }
}
