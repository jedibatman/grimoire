using System.Collections.Immutable;

namespace Grimoire.GameRules.Canonical;

/// <summary>
/// Seeded ranks: lowercase hex SHA-256 of a canonical array under the <c>rank</c> or
/// <c>shuffle</c> domain tag. Ordinal order of the hex text equals the unsigned order of the
/// digest bytes, so ranks sort as text.
/// </summary>
public static class SeededRank
{
    /// <summary>The setup shuffle scope, used for each library at game creation.</summary>
    internal const string SetupScope = "setup";

    /// <summary>Returns the rank of <c>["rank", seed, part, ...]</c>, for caller tie-breaks.</summary>
    /// <exception cref="ArgumentException">The seed is empty, or a string is not valid UTF-16.</exception>
    public static string Compute(string seed, params RulesValue[] parts)
    {
        RequireSeed(seed);
        ArgumentNullException.ThrowIfNull(parts);
        return CanonicalHash.Hex(CanonicalHash.Digest(CanonicalHash.RankTag, writer =>
        {
            writer.WriteString(seed);
            CanonicalHash.WriteParts(writer, parts);
        }));
    }

    /// <summary>The scope of a player's nth mulligan, counting from 1.</summary>
    internal static string MulliganScope(long mulliganNumber) =>
        "mulligan:" + mulliganNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The scope of a library shuffled by the search on a stack item.</summary>
    internal static string SearchScope(string stackItemId) => "search:" + stackItemId;

    /// <summary>
    /// An object's <c>sha256-rank-v1</c> shuffle rank: the hash of
    /// <c>["shuffle", seed, scope, playerId, objectId]</c>.
    /// </summary>
    internal static string ShuffleRank(string seed, string scope, string playerId, string objectId)
    {
        RequireSeed(seed);
        return CanonicalHash.Hex(CanonicalHash.Digest(CanonicalHash.ShuffleTag, writer =>
        {
            writer.WriteString(seed);
            writer.WriteString(scope);
            writer.WriteString(playerId);
            writer.WriteString(objectId);
        }));
    }

    /// <summary>
    /// Orders a library by ascending shuffle rank, breaking ties by ordinal object identifier.
    /// Every rank is 64 hex characters, so ordering by rank followed by identifier compares the
    /// rank first and the identifier second.
    /// </summary>
    internal static ImmutableArray<T> Shuffle<T>(IEnumerable<T> objects, Func<T, string> objectId, string seed, string scope, string playerId) =>
    [
        .. StableSort
            .ByOrdinal(objects.Select(item => (Key: ShuffleRank(seed, scope, playerId, objectId(item)) + objectId(item), Item: item)), static entry => entry.Key)
            .Select(static entry => entry.Item),
    ];

    private static void RequireSeed(string seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        if (seed.Length == 0)
        {
            throw new ArgumentException("A seed must not be empty.", nameof(seed));
        }
    }
}
