using System.Collections.Immutable;

namespace Grimoire.GameRules.Canonical;

/// <summary>
/// The library's only sorting entry point. LINQ ordering is stable; every call names its comparer,
/// so no sort falls back to a culture-sensitive or hash-based default.
/// </summary>
internal static class StableSort
{
    /// <summary>Sorts stably by a key with an explicit comparer.</summary>
    public static ImmutableArray<T> By<T, TKey>(IEnumerable<T> source, Func<T, TKey> key, IComparer<TKey> comparer) =>
        [.. source.OrderBy(key, comparer)];

    /// <summary>Sorts stably by a string key in ordinal order.</summary>
    public static ImmutableArray<T> ByOrdinal<T>(IEnumerable<T> source, Func<T, string> key) =>
        By(source, key, StringComparer.Ordinal);

    /// <summary>Ascending integer order, named so an integer sort or minimum never relies on a default comparer.</summary>
    public static IComparer<int> Integers => new IntegerOrder();

    private sealed class IntegerOrder : IComparer<int>
    {
        public int Compare(int x, int y) => x.CompareTo(y);
    }
}
