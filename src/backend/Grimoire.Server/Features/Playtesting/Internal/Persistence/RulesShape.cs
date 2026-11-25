using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The Commander rules shape: the two ruleset tables as the checked-in
/// <c>RulesShape.v1.json</c> records them. A database matches only on exact set equality
/// between its <c>pg_catalog</c> projection and the manifest, names included. The banlist
/// tables are not part of this shape: the deck shape owns them, and the rules shape step only
/// grants the web role <c>INSERT</c> on them.
/// </summary>
internal static class RulesShape
{
    /// <summary>The <c>shape_versions</c> key the rules step stamps.</summary>
    public const string ShapeName = "rules";

    /// <summary>The manifest version as the rules shape events carry it.</summary>
    public const int ManifestVersionNumber = 1;

    public const string Rulesets = "public.mtg_rulesets";
    public const string RuleEntries = "public.mtg_rule_entries";

    /// <summary>The deck shape's snapshot table, on which the rules step grants <c>INSERT</c>.</summary>
    public const string BanlistSnapshots = "public.mtg_banlist_snapshots";

    /// <summary>The deck shape's entry table, on which the rules step grants <c>INSERT</c>.</summary>
    public const string BanlistEntries = "public.mtg_banlist_entries";

    /// <summary>The two ruleset tables, schema-qualified, in ordinal order.</summary>
    public static IReadOnlyList<string> QualifiedTableNames { get; } =
        [.. new[] { Rulesets, RuleEntries }.Order(StringComparer.Ordinal)];

    /// <summary>The two banlist tables the rules step grants <c>INSERT</c> on, in ordinal order.</summary>
    public static IReadOnlyList<string> BanlistTables { get; } =
        [.. new[] { BanlistSnapshots, BanlistEntries }.Order(StringComparer.Ordinal)];

    /// <summary>The two ruleset tables as fact-check ownership registrations.</summary>
    public static IReadOnlyList<OwnedTable> OwnedTables { get; } =
        [.. QualifiedTableNames.Select(static name => new OwnedTable("public", name["public.".Length..]))];

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>rules</c> shape row must name.</summary>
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
        var manifest = SchemaManifest.Load(".RulesShape.v1.json");
        if (!manifest.Version.Equals("v1", StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(QualifiedTableNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The rules shape manifest is invalid.");
        }

        return manifest;
    }
}
