using System.Collections.Immutable;
using System.Globalization;
using System.Text;

// Deliberate violations of the purity rules. Each probe breaks one rule once; PurityRuleTests
// requires the scanner to report exactly these. They are never called.
#pragma warning disable CA1305, CA1307, CA1309, CA1310

namespace Grimoire.GameRules.Tests.PurityProbes;

internal sealed class DictionaryFieldProbe
{
    internal readonly Dictionary<int, int> Values = [];
}

internal sealed class ImmutableHashSetArgumentProbe
{
    internal readonly ImmutableArray<ImmutableHashSet<int>> Sets = [];
}

internal static class HashSetLocalProbe
{
    internal static int Count(int value)
    {
        var values = new HashSet<int> { value };
        return values.Count;
    }
}

internal static class ComparerlessOrderByProbe
{
    internal static string First(string[] values) => values.OrderBy(static value => value).First();
}

internal static class ArraySortProbe
{
    internal static void Sort(int[] values) => Array.Sort(values);
}

internal static class UtcNowProbe
{
    internal static DateTime Read() => DateTime.UtcNow;
}

internal static class TodayProbe
{
    internal static DateTime Read() => DateTime.Today;
}

internal static class LocalTimeZoneProbe
{
    internal static TimeZoneInfo Read() => TimeZoneInfo.Local;
}

internal static class CurrentCultureProbe
{
    internal static CultureInfo Read() => CultureInfo.CurrentCulture;
}

internal static class StringHashCodeProbe
{
    internal static int Hash(string value) => value.GetHashCode();
}

internal static class MutableStaticFieldProbe
{
    internal static int counter;

    internal static int Next() => ++counter;
}

internal static class StaticArrayProbe
{
    internal static readonly int[] Values = new int[1];
}

internal static class OutsideAllowlistProbe
{
    internal static Uri Address() => new("https://example.invalid/");
}

internal static class NotImplementedProbe
{
    internal static int Stub() => throw new NotImplementedException();
}

internal static class ThreadIdProbe
{
    internal static int Read() => Environment.CurrentManagedThreadId;
}

internal static class LambdaClockProbe
{
    internal static Func<DateTime> Read() => static () => DateTime.UtcNow;
}

internal static class LocalFunctionClockProbe
{
    internal static DateTime Read()
    {
        return Now();

        static DateTime Now() => DateTime.UtcNow;
    }
}

internal static class IteratorClockProbe
{
    internal static IEnumerable<DateTime> Read()
    {
        yield return DateTime.UtcNow;
    }
}

internal static class SortedOutsideFactoryProbe
{
    internal static ImmutableSortedSet<int> Create() => ImmutableSortedSet.Create<int>();
}

internal static class ToLocalTimeProbe
{
    internal static DateTimeOffset Read(DateTimeOffset value) => value.ToLocalTime();
}

internal static class StringCompareProbe
{
    internal static int Compare(string left, string right) => string.Compare(left, right, StringComparison.Ordinal);
}

internal static class StringCompareToProbe
{
    internal static int Compare(string left, string right) => left.CompareTo(right);
}

internal static class IgnoreCaseComparerProbe
{
    internal static StringComparer Read() => StringComparer.OrdinalIgnoreCase;
}

internal static class DefaultStringComparerProbe
{
    internal static Comparer<string> Read() => Comparer<string>.Default;
}

internal static class SpanCompareProbe
{
    internal static int Compare(string left, string right) =>
        left.AsSpan().CompareTo(right.AsSpan(), StringComparison.InvariantCulture);
}

internal static class SequenceCompareProbe
{
    internal static int Compare(string left, string right) => left.AsSpan().SequenceCompareTo(right.AsSpan());
}

internal static class ShuffleProbe
{
    internal static IEnumerable<int> Shuffle(int[] values) => values.Shuffle();
}

internal static class CountByProbe
{
    internal static IEnumerable<KeyValuePair<int, int>> Count(int[] values) => values.CountBy(static value => value);
}

internal static class AggregateByProbe
{
    internal static IEnumerable<KeyValuePair<int, int>> Sum(int[] values) =>
        values.AggregateBy(static value => value, 0, static (total, value) => total + value);
}

internal static class NumericToStringProbe
{
    internal static string Format(long value) => value.ToString();
}

internal static class StringBuilderAppendProbe
{
    internal static StringBuilder Append(StringBuilder builder, long value) => builder.Append(value);
}

internal static class InterpolationProbe
{
    internal static string Format(long value) => $"value {value}";
}

internal static class GenericMaxProbe
{
    internal static T? Largest<T>(IEnumerable<T> values) => values.Max();
}

internal static class BinarySearchProbe
{
    internal static int Find(ImmutableArray<string> values, string value) => ImmutableArray.BinarySearch(values, value);
}

internal static class WithComparerProbe
{
    internal static ImmutableSortedSet<string> Reorder(ImmutableSortedSet<string> set) => set.WithComparer(StringComparer.Ordinal);
}

internal static class BuilderComparerProbe
{
    internal static void Reorder(ImmutableSortedDictionary<string, int>.Builder builder) => builder.KeyComparer = StringComparer.Ordinal;
}

internal sealed class HandWrittenPrintMembersProbe(long value)
{
    internal bool PrintMembers(StringBuilder builder)
    {
        builder.Append(value);
        return true;
    }
}

/// <summary>A record whose compiler-generated PrintMembers the formatting rule must not report.</summary>
internal sealed record CompilerPrintMembersProbe
{
    public long Count { get; init; }
}
