using System.Collections.Immutable;
using System.IO.Compression;
using System.Text.Json;
using Grimoire.GameRules.Tests.Compilation.Seed;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>The keywords of the committed seed: how many Oracle cards it holds, and their distinct keywords.</summary>
internal sealed record SeedKeywordSet(int OracleCards, ImmutableSortedSet<string> Keywords)
{
    /// <summary>The distinct keywords lowered with <c>ToLowerInvariant</c>, for keyword equality.</summary>
    public ImmutableSortedSet<string> Lowered { get; } = Keywords.Select(static keyword => keyword.ToLowerInvariant()).ToImmutableSortedSet(StringComparer.Ordinal);
}

/// <summary>
/// Reads every Oracle card's keyword list from the committed seed print file, whatever its
/// legality, the way <see cref="CatalogSeedReader"/> walks the file: it streams the gzip print array,
/// skips a print with no top-level or an empty <c>oracle_id</c>, and keeps the first print of each
/// Oracle card. That reader checks that later prints agree with the first.
/// </summary>
internal static class SeedKeywords
{
    private static readonly Lazy<SeedKeywordSet> CommittedSet = new(() => Read(CatalogSeedReader.CardsPath));

    /// <summary>The committed seed's keywords, read once per test run.</summary>
    public static SeedKeywordSet Committed => CommittedSet.Value;

    public static SeedKeywordSet Read(string path)
    {
        using var file = File.OpenRead(path);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        return Read(gzip);
    }

    public static SeedKeywordSet Read(Stream prints)
    {
        var oracleCards = new SortedSet<string>(StringComparer.Ordinal);
        var keywords = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var print in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(prints).ToBlockingEnumerable())
        {
            if (print.ValueKind != JsonValueKind.Object || !print.TryGetProperty("oracle_id", out var oracle) ||
                oracle.ValueKind != JsonValueKind.String || oracle.GetString() is not { Length: > 0 } oracleId ||
                !oracleCards.Add(oracleId))
            {
                continue;
            }

            if (print.TryGetProperty("keywords", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                keywords.UnionWith(list.EnumerateArray()
                    .Where(static item => item.ValueKind == JsonValueKind.String)
                    .Select(static item => item.GetString()!));
            }
        }

        return new SeedKeywordSet(oracleCards.Count, keywords.ToImmutableSortedSet(StringComparer.Ordinal));
    }
}
