using System.Text.RegularExpressions;
using Xunit.Sdk;
using Xunit.v3;

namespace Grimoire.Server.IntegrationTests.Harness;

/// <summary>
/// Queues the test collections with the largest weight in <see cref="CollectionWeights"/>
/// first, then the collections without a weight in ordinal order of their display names, so
/// the order is the same from run to run. It changes only when a collection starts, never
/// which tests run.
/// </summary>
public sealed partial class LongestFirstCollectionOrderer : ITestCollectionOrderer
{
    private readonly IReadOnlyDictionary<string, int> _weights;

    public LongestFirstCollectionOrderer()
        : this(CollectionWeights.Seconds)
    {
    }

    internal LongestFirstCollectionOrderer(IReadOnlyDictionary<string, int> weights)
    {
        _weights = weights;
    }

    public IReadOnlyCollection<TTestCollection> OrderTestCollections<TTestCollection>(
        IReadOnlyCollection<TTestCollection> testCollections)
        where TTestCollection : notnull, ITestCollection
    {
        ArgumentNullException.ThrowIfNull(testCollections);
        return testCollections
            .Select(collection => (
                Collection: collection,
                Weight: _weights.TryGetValue(Key(collection.TestCollectionDisplayName), out var seconds)
                    ? seconds
                    : (int?)null))
            .OrderBy(entry => entry.Weight is null)
            .ThenByDescending(entry => entry.Weight)
            .ThenBy(entry => entry.Collection.TestCollectionDisplayName, StringComparer.Ordinal)
            .Select(entry => entry.Collection)
            .ToList();
    }

    /// <summary>
    /// A collection's weight key: a named collection's name, or the fully qualified class name
    /// of a per-class collection (<c>Test collection for &lt;class&gt; (id: &lt;hash&gt;)</c>).
    /// The validate run history applies the same rule.
    /// </summary>
    internal static string Key(string displayName) =>
        PerClassCollectionName().Replace(displayName, "$1");

    [GeneratedRegex(@"^Test collection for (\S+?)(?: \(id: [0-9a-f]+\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex PerClassCollectionName();
}
