using System.Collections.Immutable;

namespace Grimoire.GameRules.Canonical;

/// <summary>
/// The only place the library creates a sorted collection. Every keyed collection is string-keyed
/// and ordered by <see cref="StringComparer.Ordinal"/>; the default comparer of the immutable sorted
/// collections is culture-sensitive for strings, so the architecture tests reject any other
/// creation site.
/// </summary>
internal static class SortedKeyed
{
    public static ImmutableSortedDictionary<string, TValue> Empty<TValue>() =>
        ImmutableSortedDictionary.Create<string, TValue>(StringComparer.Ordinal);

    public static ImmutableSortedSet<string> EmptySet() => ImmutableSortedSet.Create<string>(StringComparer.Ordinal);

    public static ImmutableSortedDictionary<string, TValue>.Builder Builder<TValue>() =>
        ImmutableSortedDictionary.CreateBuilder<string, TValue>(StringComparer.Ordinal);

    /// <summary>Builds a dictionary, rejecting duplicate and null keys.</summary>
    /// <exception cref="ArgumentException">Two pairs have equal keys, or a key is null.</exception>
    public static ImmutableSortedDictionary<string, TValue> From<TValue>(IEnumerable<KeyValuePair<string, TValue>> pairs)
    {
        var builder = Builder<TValue>();
        foreach (var pair in pairs)
        {
            if (pair.Key is null)
            {
                throw new ArgumentException("A key is null.", nameof(pairs));
            }

            if (builder.ContainsKey(pair.Key))
            {
                throw new ArgumentException("Duplicate key \"" + pair.Key + "\".", nameof(pairs));
            }

            builder.Add(pair.Key, pair.Value);
        }

        return builder.ToImmutable();
    }

    /// <summary>Builds a set; duplicate values collapse.</summary>
    public static ImmutableSortedSet<string> SetFrom(IEnumerable<string> values) =>
        ImmutableSortedSet.CreateRange(StringComparer.Ordinal, values);

    /// <summary>
    /// Returns <paramref name="dictionary"/> ordered by <see cref="StringComparer.Ordinal"/>. A caller
    /// outside the library may build a sorted dictionary with another comparer; ordinal order is the
    /// finest string order, so re-sorting never merges keys.
    /// </summary>
    public static ImmutableSortedDictionary<string, TValue> Ordinal<TValue>(ImmutableSortedDictionary<string, TValue> dictionary) =>
        ReferenceEquals(dictionary.KeyComparer, StringComparer.Ordinal)
            ? dictionary
            : dictionary.WithComparers(StringComparer.Ordinal);

    public static bool IsOrdinal<TValue>(ImmutableSortedDictionary<string, TValue> dictionary) =>
        ReferenceEquals(dictionary.KeyComparer, StringComparer.Ordinal);
}
