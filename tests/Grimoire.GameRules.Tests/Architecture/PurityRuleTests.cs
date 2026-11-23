using System.Reflection;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.PurityProbes;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>
/// The IL and static-state purity rules over the library and over the <c>PurityProbes</c>
/// namespace, which the rules must report exactly.
/// </summary>
public sealed class PurityRuleTests
{
    /// <summary>
    /// Off until every lane stub body is replaced; the probes are always checked.
    /// </summary>
    private const bool LibraryBansNotImplementedException = false;

    private const string ProbeNamespace = "Grimoire.GameRules.Tests.PurityProbes";
    private const string Probe = ProbeNamespace + ".";
    private static readonly Assembly Library = typeof(RulesContract).Assembly;
    private static readonly MetadataScan LibraryScan = MetadataScanner.Scan(Library.Location, static _ => true, sweepTables: true);
    private static readonly MetadataScan ProbeScan = MetadataScanner.Scan(
        typeof(DictionaryFieldProbe).Assembly.Location,
        static owner => owner.StartsWith(Probe, StringComparison.Ordinal),
        sweepTables: false);

    private static readonly Lazy<Violation[]> LibraryViolations = new(() =>
        [.. PurityRules.Evaluate(LibraryScan, Library, LibraryBansNotImplementedException)]);

    [Fact]
    public void LibraryScanFindsTypesAndReferences()
    {
        Assert.Contains("Grimoire.GameRules.Engine.RulesContract", LibraryScan.ScannedTypes);
        Assert.Contains(LibraryScan.ScannedTypes, static type => type.Contains("<>c", StringComparison.Ordinal));
        Assert.Contains(LibraryScan.References, static reference => !reference.IsLocal && reference.MemberName is not null);
        Assert.Contains(LibraryScan.References, static reference => reference.Owner == "<assembly>");
    }

    [Fact]
    public void LibraryUsesOnlyAllowlistedTypesAndMembers() => AssertNone(PurityRules.Reference);

    [Fact]
    public void LibraryCallsNoAmbientApi() => AssertNone(PurityRules.Ambient);

    [Fact]
    public void LibraryUsesNoHashOrderedCollectionOrOtherStringOrder() => AssertNone(PurityRules.Ordering);

    [Fact]
    public void LibraryCreatesSortedCollectionsOnlyInSortedKeyed()
    {
        Assert.Contains(LibraryScan.References, static reference =>
            reference.Owner == "Grimoire.GameRules.Canonical.SortedKeyed" &&
            reference.Target == "System.Collections.Immutable.ImmutableSortedDictionary::Create");
        AssertNone(PurityRules.Ordering);
    }

    [Fact]
    public void LibrarySortsOnlyStablyWithAComparer()
    {
        Assert.Contains(LibraryScan.References, static reference =>
            reference.Owner == "Grimoire.GameRules.Canonical.StableSort" && reference.Target == "System.Linq.Enumerable::OrderBy");
        AssertNone(PurityRules.Sorting);
    }

    [Fact]
    public void LibraryFormatsOnlyWithAProvider() => AssertNone(PurityRules.Formatting);

    [Fact]
    public void LibraryHoldsNoMutableStaticState()
    {
        Assert.Empty(PurityRules.EvaluateStaticState(Library.GetTypes(), Library));
    }

    [Fact]
    public void LibraryNotImplementedExceptionBanFollowsItsToggle() => AssertNone(PurityRules.NotImplemented);

    [Fact]
    public void RulesReportExactlyTheProbeViolations()
    {
        Assert.NotEmpty(ProbeScan.ScannedTypes);
        var probeTypes = typeof(DictionaryFieldProbe).Assembly.GetTypes()
            .Where(static type => type.Namespace == ProbeNamespace);
        var reported = PurityRules.Evaluate(ProbeScan, typeof(DictionaryFieldProbe).Assembly, banNotImplemented: true)
            .Concat(PurityRules.EvaluateStaticState(probeTypes, Library))
            .Select(static violation => violation.Short)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

        string[] expected =
        [
            $"ambient: {Probe}CurrentCultureProbe -> System.Globalization.CultureInfo::get_CurrentCulture",
            $"ambient: {Probe}IteratorClockProbe -> System.DateTime::get_UtcNow",
            $"ambient: {Probe}LambdaClockProbe -> System.DateTime::get_UtcNow",
            $"ambient: {Probe}LocalFunctionClockProbe -> System.DateTime::get_UtcNow",
            $"ambient: {Probe}LocalTimeZoneProbe -> System.TimeZoneInfo",
            $"ambient: {Probe}LocalTimeZoneProbe -> System.TimeZoneInfo::get_Local",
            $"ambient: {Probe}StringHashCodeProbe -> System.Object::GetHashCode",
            $"ambient: {Probe}ThreadIdProbe -> System.Environment::get_CurrentManagedThreadId",
            $"ambient: {Probe}ToLocalTimeProbe -> System.DateTimeOffset::ToLocalTime",
            $"ambient: {Probe}TodayProbe -> System.DateTime::get_Today",
            $"ambient: {Probe}UtcNowProbe -> System.DateTime::get_UtcNow",
            $"formatting: {Probe}HandWrittenPrintMembersProbe -> System.Text.StringBuilder::Append(System.Int64)",
            $"formatting: {Probe}InterpolationProbe -> System.Runtime.CompilerServices.DefaultInterpolatedStringHandler::.ctor(System.Int32, System.Int32)",
            $"formatting: {Probe}NumericToStringProbe -> System.Int64::ToString()",
            $"formatting: {Probe}StringBuilderAppendProbe -> System.Text.StringBuilder::Append(System.Int64)",
            $"not-implemented: {Probe}NotImplementedProbe -> System.NotImplementedException",
            $"ordering: {Probe}AggregateByProbe -> System.Linq.Enumerable::AggregateBy",
            $"ordering: {Probe}BuilderComparerProbe -> System.Collections.Immutable.ImmutableSortedDictionary`2+Builder::set_KeyComparer",
            $"ordering: {Probe}CountByProbe -> System.Linq.Enumerable::CountBy",
            $"ordering: {Probe}DefaultStringComparerProbe -> System.Collections.Generic.Comparer`1::get_Default",
            $"ordering: {Probe}DictionaryFieldProbe -> System.Collections.Generic.Dictionary`2",
            $"ordering: {Probe}HashSetLocalProbe -> System.Collections.Generic.HashSet`1",
            $"ordering: {Probe}IgnoreCaseComparerProbe -> System.StringComparer::get_OrdinalIgnoreCase",
            $"ordering: {Probe}ImmutableHashSetArgumentProbe -> System.Collections.Immutable.ImmutableHashSet`1",
            $"ordering: {Probe}SequenceCompareProbe -> System.MemoryExtensions::SequenceCompareTo",
            $"ordering: {Probe}ShuffleProbe -> System.Linq.Enumerable::Shuffle",
            $"ordering: {Probe}SortedOutsideFactoryProbe -> System.Collections.Immutable.ImmutableSortedSet::Create",
            $"ordering: {Probe}SpanCompareProbe -> System.MemoryExtensions::CompareTo",
            $"ordering: {Probe}StringCompareProbe -> System.String::Compare",
            $"ordering: {Probe}StringCompareToProbe -> System.String::CompareTo",
            $"ordering: {Probe}WithComparerProbe -> System.Collections.Immutable.ImmutableSortedSet`1::WithComparer",
            $"reference: {Probe}ArraySortProbe -> System.Array::Sort",
            $"reference: {Probe}CurrentCultureProbe -> System.Globalization.CultureInfo::get_CurrentCulture",
            $"reference: {Probe}DefaultStringComparerProbe -> System.Collections.Generic.Comparer`1::get_Default",
            $"reference: {Probe}DictionaryFieldProbe -> System.Collections.Generic.Dictionary`2",
            $"reference: {Probe}HashSetLocalProbe -> System.Collections.Generic.HashSet`1",
            $"reference: {Probe}IgnoreCaseComparerProbe -> System.StringComparer::get_OrdinalIgnoreCase",
            $"reference: {Probe}ImmutableHashSetArgumentProbe -> System.Collections.Immutable.ImmutableHashSet`1",
            $"reference: {Probe}IteratorClockProbe -> System.DateTime::get_UtcNow",
            $"reference: {Probe}LambdaClockProbe -> System.DateTime::get_UtcNow",
            $"reference: {Probe}LocalFunctionClockProbe -> System.DateTime::get_UtcNow",
            $"reference: {Probe}LocalTimeZoneProbe -> System.TimeZoneInfo",
            $"reference: {Probe}OutsideAllowlistProbe -> System.Uri",
            $"reference: {Probe}ToLocalTimeProbe -> System.DateTimeOffset::ToLocalTime",
            $"reference: {Probe}TodayProbe -> System.DateTime::get_Today",
            $"reference: {Probe}UtcNowProbe -> System.DateTime::get_UtcNow",
            $"sorting: {Probe}ArraySortProbe -> System.Array::Sort",
            $"sorting: {Probe}BinarySearchProbe -> System.Collections.Immutable.ImmutableArray::BinarySearch",
            $"sorting: {Probe}ComparerlessOrderByProbe -> System.Linq.Enumerable::OrderBy",
            $"sorting: {Probe}GenericMaxProbe -> System.Linq.Enumerable::Max",
            $"static-state: {Probe}MutableStaticFieldProbe -> {Probe}MutableStaticFieldProbe.counter (not readonly)",
            $"static-state: {Probe}StaticArrayProbe -> {Probe}StaticArrayProbe.Values (array)",
        ];

        AssertSame(expected, [.. reported]);
    }

    /// <summary>Compares two lists, naming every missing and unexpected entry on failure.</summary>
    internal static void AssertSame(IReadOnlyCollection<string> expected, IReadOnlyCollection<string> actual)
    {
        var missing = expected.Except(actual, StringComparer.Ordinal).ToArray();
        var unexpected = actual.Except(expected, StringComparer.Ordinal).ToArray();
        Assert.True(
            missing.Length == 0 && unexpected.Length == 0,
            $"Missing:\n{string.Join("\n", missing)}\nUnexpected:\n{string.Join("\n", unexpected)}");
    }

    private static void AssertNone(string rule)
    {
        Assert.NotEmpty(LibraryScan.References);
        var violations = LibraryViolations.Value
            .Where(violation => violation.Rule == rule)
            .Select(static violation => violation.ToString())
            .ToArray();
        Assert.True(violations.Length == 0, string.Join("\n", violations));
    }
}
