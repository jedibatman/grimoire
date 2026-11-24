using Grimoire.Server.Infrastructure.Persistence;
using Grimoire.Server.Infrastructure.Persistence.Schema;

namespace Grimoire.Server.Features.Decks.Internal.Persistence;

/// <summary>
/// The deck shape: the three deck tables and the two banlist tables as the checked-in
/// <c>DeckShape.v1.json</c> records them. A database matches only on exact set equality
/// between its <c>pg_catalog</c> projection and the manifest, names included.
/// </summary>
internal static class DeckShape
{
    /// <summary>The <c>shape_versions</c> key the deck step stamps.</summary>
    public const string ShapeName = "decks";

    public const string Decks = "public.decks";
    public const string DeckEntries = "public.deck_entries";
    public const string DeckCommanders = "public.deck_commanders";
    public const string BanlistSnapshots = "public.mtg_banlist_snapshots";
    public const string BanlistEntries = "public.mtg_banlist_entries";

    /// <summary>The three tables the web role reads and writes.</summary>
    public static IReadOnlyList<string> DeckTables { get; } = [Decks, DeckEntries, DeckCommanders];

    /// <summary>The two tables the web role only reads, until the rules shape step grants <c>INSERT</c>.</summary>
    public static IReadOnlyList<string> BanlistTables { get; } = [BanlistSnapshots, BanlistEntries];

    /// <summary>The five tables, schema-qualified, in ordinal order.</summary>
    public static IReadOnlyList<string> QualifiedTableNames { get; } =
        [.. DeckTables.Concat(BanlistTables).Order(StringComparer.Ordinal)];

    private static readonly Lazy<SchemaManifest> CurrentManifest = new(Load);

    /// <summary>The manifest version the <c>decks</c> shape row must name.</summary>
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
        var manifest = SchemaManifest.Load(".DeckShape.v1.json");
        if (!manifest.Version.Equals("v1", StringComparison.Ordinal) ||
            manifest.Shape.Extensions.Count != 0 ||
            !manifest.Shape.QualifiedTableNames.SequenceEqual(QualifiedTableNames, StringComparer.Ordinal))
        {
            throw new InvalidOperationException("The deck shape manifest is invalid.");
        }

        return manifest;
    }
}
