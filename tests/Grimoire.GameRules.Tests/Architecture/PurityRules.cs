using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>A rule violation. <see cref="Short"/> is what the probe test compares exactly.</summary>
internal sealed record Violation(string Rule, string Owner, string Location, string Target)
{
    public string Short => $"{Rule}: {Owner} -> {Target}";

    public override string ToString() => $"{Rule}: {Location} -> {Target}";
}

/// <summary>
/// The library's purity rules, as pure functions over a metadata scan. The same functions run
/// over the library and over the <c>PurityProbes</c> namespace.
/// </summary>
internal static class PurityRules
{
    public const string Reference = "reference";
    public const string Ambient = "ambient";
    public const string Ordering = "ordering";
    public const string Sorting = "sorting";
    public const string Formatting = "formatting";
    public const string StaticState = "static-state";
    public const string NotImplemented = "not-implemented";

    private const string LibraryNamespace = "Grimoire.GameRules";
    private const string SortedKeyedType = "Grimoire.GameRules.Canonical.SortedKeyed";

    /// <summary>
    /// Types the library may use in full. Entries are exact type names, never prefixes, reconciled
    /// against the references the compiler emits for the library.
    /// </summary>
    public static readonly ImmutableSortedSet<string> AllowedTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            // System: primitives and values.
            "System.Boolean", "System.Byte", "System.SByte", "System.Char", "System.Int16", "System.UInt16",
            "System.Int32", "System.UInt32", "System.Int64", "System.UInt64", "System.Single", "System.Double",
            "System.Decimal", "System.IntPtr", "System.UIntPtr", "System.String", "System.Object", "System.Void",
            "System.ValueType", "System.Enum", "System.Attribute", "System.Nullable`1", "System.Index", "System.Range",
            "System.StringComparison", "System.IFormatProvider", "System.Math", "System.Span`1", "System.ReadOnlySpan`1",
            "System.Memory`1", "System.ReadOnlyMemory`1", "System.MemoryExtensions", "System.IEquatable`1",
            "System.IComparable`1", "System.IDisposable", "System.RuntimeTypeHandle", "System.RuntimeFieldHandle",
            "System.ValueTuple`2", "System.ValueTuple`3",
            "System.Func`1", "System.Func`2", "System.Func`3", "System.Func`4", "System.Func`5",
            "System.Action", "System.Action`1", "System.Action`2", "System.Action`3",

            // System: exception types.
            "System.Exception", "System.ArgumentException", "System.ArgumentNullException",
            "System.ArgumentOutOfRangeException", "System.InvalidOperationException", "System.NotSupportedException",
            "System.NotImplementedException", "System.FormatException", "System.OverflowException",
            "System.IndexOutOfRangeException", "System.Collections.Generic.KeyNotFoundException",

            "System.Buffers.ArrayBufferWriter`1", "System.Buffers.IBufferWriter`1", "System.Buffers.OperationStatus",

            // Compiler-emitted for iterators, foreach, collection expressions, required members,
            // params, and record clones.
            "System.Collections.IEnumerator", "System.Collections.IEnumerable", "System.Collections.ICollection",
            "System.Collections.IList", "System.ObsoleteAttribute", "System.ParamArrayAttribute",
            "System.Runtime.CompilerServices.PreserveBaseOverridesAttribute",

            "System.Collections.Generic.IEnumerable`1", "System.Collections.Generic.IEnumerator`1",
            "System.Collections.Generic.IComparer`1", "System.Collections.Generic.IEqualityComparer`1",
            "System.Collections.Generic.IReadOnlyCollection`1", "System.Collections.Generic.IReadOnlyList`1",
            "System.Collections.Generic.IReadOnlyDictionary`2", "System.Collections.Generic.ICollection`1",
            "System.Collections.Generic.IList`1", "System.Collections.Generic.IDictionary`2",
            "System.Collections.Generic.KeyValuePair`2", "System.Collections.Generic.KeyValuePair",

            "System.Collections.Immutable.ImmutableArray", "System.Collections.Immutable.ImmutableArray`1",
            "System.Collections.Immutable.ImmutableArray`1+Builder", "System.Collections.Immutable.ImmutableArray`1+Enumerator",
            "System.Collections.Immutable.ImmutableList", "System.Collections.Immutable.ImmutableList`1",
            "System.Collections.Immutable.ImmutableList`1+Builder", "System.Collections.Immutable.ImmutableList`1+Enumerator",
            "System.Collections.Immutable.ImmutableSortedDictionary", "System.Collections.Immutable.ImmutableSortedDictionary`2",
            "System.Collections.Immutable.ImmutableSortedDictionary`2+Builder",
            "System.Collections.Immutable.ImmutableSortedDictionary`2+Enumerator",
            "System.Collections.Immutable.ImmutableSortedSet", "System.Collections.Immutable.ImmutableSortedSet`1",
            "System.Collections.Immutable.ImmutableSortedSet`1+Builder",
            "System.Collections.Immutable.ImmutableSortedSet`1+Enumerator",
            "System.Collections.Immutable.IImmutableList`1",

            "System.Linq.Enumerable", "System.Linq.IOrderedEnumerable`1", "System.Linq.IGrouping`2",
            "System.Linq.ImmutableArrayExtensions",

            "System.Security.Cryptography.SHA256",

            "System.Text.StringBuilder", "System.Text.Rune",

            "System.Text.RegularExpressions.Regex", "System.Text.RegularExpressions.RegexOptions",
            "System.Text.RegularExpressions.Match", "System.Text.RegularExpressions.Group",
            "System.Text.RegularExpressions.GroupCollection", "System.Text.RegularExpressions.Capture",

            "System.Globalization.NumberStyles", "System.Globalization.UnicodeCategory",

            "System.Threading.Interlocked", "System.Threading.Volatile",

            // Interpolation; the formatting rule bans the provider-less constructor.
            "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler",

            // Attributes and compiler helpers.
            "System.Runtime.CompilerServices.CompilerGeneratedAttribute",
            "System.Runtime.CompilerServices.CompilationRelaxationsAttribute",
            "System.Runtime.CompilerServices.RuntimeCompatibilityAttribute",
            "System.Runtime.CompilerServices.InternalsVisibleToAttribute",
            "System.Runtime.CompilerServices.NullableAttribute", "System.Runtime.CompilerServices.NullableContextAttribute",
            "System.Runtime.CompilerServices.NullablePublicOnlyAttribute",
            "System.Runtime.CompilerServices.RefSafetyRulesAttribute", "System.Runtime.CompilerServices.IsReadOnlyAttribute",
            "System.Runtime.CompilerServices.IsByRefLikeAttribute", "System.Runtime.CompilerServices.ScopedRefAttribute",
            "System.Runtime.CompilerServices.IsExternalInit", "System.Runtime.CompilerServices.IteratorStateMachineAttribute",
            "System.Runtime.CompilerServices.ExtensionAttribute", "System.Runtime.CompilerServices.TupleElementNamesAttribute",
            "System.Runtime.CompilerServices.ParamCollectionAttribute",
            "System.Runtime.CompilerServices.RequiredMemberAttribute",
            "System.Runtime.CompilerServices.CompilerFeatureRequiredAttribute",
            "System.Runtime.CompilerServices.InlineArray2`1", "System.Runtime.CompilerServices.InlineArray3`1",
            "System.Runtime.CompilerServices.InlineArray4`1", "System.Runtime.CompilerServices.InlineArray5`1",
            "System.Runtime.CompilerServices.InlineArray6`1", "System.Runtime.CompilerServices.InlineArray7`1",
            "System.Runtime.CompilerServices.InlineArray8`1", "System.Runtime.CompilerServices.InlineArray9`1",
            "System.Runtime.CompilerServices.InlineArray10`1", "System.Runtime.CompilerServices.InlineArray11`1",
            "System.Runtime.CompilerServices.InlineArray12`1", "System.Runtime.CompilerServices.InlineArray13`1",
            "System.Runtime.CompilerServices.InlineArray14`1", "System.Runtime.CompilerServices.InlineArray15`1",
            "System.Runtime.CompilerServices.InlineArray16`1",
            "System.Runtime.InteropServices.InAttribute",
            "System.Diagnostics.DebuggableAttribute", "System.Diagnostics.DebuggableAttribute+DebuggingModes",
            "System.Diagnostics.DebuggerHiddenAttribute", "System.Diagnostics.DebuggerBrowsableAttribute",
            "System.Diagnostics.DebuggerBrowsableState", "System.Diagnostics.DebuggerDisplayAttribute",
            "System.Diagnostics.DebuggerStepThroughAttribute", "System.Diagnostics.DebuggerNonUserCodeAttribute",
            "System.Diagnostics.CodeAnalysis.MaybeNullWhenAttribute", "System.Diagnostics.CodeAnalysis.NotNullWhenAttribute",
            "System.Diagnostics.CodeAnalysis.NotNullAttribute", "System.Diagnostics.CodeAnalysis.MaybeNullAttribute",
            "System.Diagnostics.CodeAnalysis.AllowNullAttribute", "System.Diagnostics.CodeAnalysis.DisallowNullAttribute",
            "System.Diagnostics.CodeAnalysis.NotNullIfNotNullAttribute",
            "System.Diagnostics.CodeAnalysis.MemberNotNullAttribute", "System.Diagnostics.CodeAnalysis.MemberNotNullWhenAttribute",
            "System.Diagnostics.CodeAnalysis.DoesNotReturnAttribute",
            "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute",
            "System.Reflection.AssemblyCompanyAttribute", "System.Reflection.AssemblyConfigurationAttribute",
            "System.Reflection.AssemblyFileVersionAttribute", "System.Reflection.AssemblyInformationalVersionAttribute",
            "System.Reflection.AssemblyProductAttribute", "System.Reflection.AssemblyTitleAttribute",
            "System.Reflection.DefaultMemberAttribute",
            "System.Runtime.Versioning.TargetFrameworkAttribute",
        ]);

    /// <summary>Types the library may use only through the listed members (exact <c>Type::member</c> names).</summary>
    public static readonly ImmutableSortedSet<string> AllowedMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            // Records emit these.
            "System.Type::GetTypeFromHandle", "System.Type::op_Equality", "System.Type::op_Inequality",
            "System.Collections.Generic.EqualityComparer`1::get_Default",
            "System.Collections.Generic.EqualityComparer`1::Equals",
            "System.Collections.Generic.EqualityComparer`1::GetHashCode",
            "System.Runtime.CompilerServices.RuntimeHelpers::EnsureSufficientExecutionStack",

            // Collection expressions and params spans emit these.
            "System.Array::Empty",
            "System.Runtime.CompilerServices.RuntimeHelpers::InitializeArray",
            "System.Runtime.CompilerServices.RuntimeHelpers::CreateSpan",
            "System.Runtime.CompilerServices.Unsafe::Add", "System.Runtime.CompilerServices.Unsafe::As",
            "System.Runtime.CompilerServices.Unsafe::AsRef",
            "System.Runtime.InteropServices.MemoryMarshal::CreateReadOnlySpan",
            "System.Runtime.InteropServices.MemoryMarshal::CreateSpan",
            "System.Runtime.InteropServices.ImmutableCollectionsMarshal::AsImmutableArray",

            // Iterators emit this; the ambient rule allows it only inside an iterator state machine.
            "System.Environment::get_CurrentManagedThreadId",

            // Dates: UTC normalization, comparison, and invariant formatting only.
            "System.DateTimeOffset::ToUniversalTime", "System.DateTimeOffset::ToString",
            "System.DateTimeOffset::get_UtcDateTime", "System.DateTimeOffset::get_Offset",
            "System.DateTimeOffset::get_UtcTicks", "System.DateTimeOffset::get_UnixEpoch",
            "System.DateTimeOffset::op_Equality", "System.DateTimeOffset::op_Inequality",
            "System.DateTimeOffset::Equals", "System.DateTimeOffset::CompareTo",
            "System.DateOnly::ToString", "System.DateOnly::op_Equality", "System.DateOnly::op_Inequality",
            "System.DateOnly::Equals", "System.DateOnly::CompareTo", "System.DateOnly::.ctor",

            // Strings compare only by ordinal.
            "System.StringComparer::get_Ordinal",

            "System.Collections.Generic.Comparer`1::Create", "System.Collections.Generic.Comparer`1::Compare",
            "System.Globalization.CultureInfo::get_InvariantCulture",
            "System.Text.Encoding::get_UTF8", "System.Text.Encoding::GetBytes", "System.Text.Encoding::GetString",
            "System.Text.Encoding::GetByteCount",
            "System.Convert::ToHexStringLower", "System.Convert::FromHexString",
        ]);

    /// <summary>
    /// Types usable only through <see cref="AllowedMembers"/>, including the date types. <c>TimeSpan</c>
    /// appears only as the type of <c>Regex.InfiniteMatchTimeout</c>, so none of its members is allowed.
    /// </summary>
    private static readonly ImmutableSortedSet<string> MemberRestrictedTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            .. AllowedMembers.Select(static member => member[..member.IndexOf("::", StringComparison.Ordinal)]),
            "System.DateTime", "System.DateTimeOffset", "System.DateOnly", "System.TimeSpan",
        ]);

    private static readonly ImmutableSortedSet<string> AmbientMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.DateTime::get_Now", "System.DateTime::get_UtcNow", "System.DateTime::get_Today",
            "System.DateTime::ToLocalTime", "System.DateTime::ToUniversalTime",
            "System.DateTimeOffset::get_Now", "System.DateTimeOffset::get_UtcNow", "System.DateTimeOffset::ToLocalTime",
            "System.DateTimeOffset::get_LocalDateTime",
            "System.Guid::NewGuid", "System.Threading.Tasks.Task::Run",
            "System.Globalization.CultureInfo::get_CurrentCulture", "System.Globalization.CultureInfo::get_CurrentUICulture",

            // C# compiles s.GetHashCode() on a string to a virtual call of Object::GetHashCode, so
            // banning String::GetHashCode alone cannot see it; no virtual GetHashCode call is allowed.
            "System.String::GetHashCode", "System.Object::GetHashCode",
        ]);

    private static readonly ImmutableSortedSet<string> AmbientTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.TimeProvider", "System.TimeZoneInfo", "System.Random", "System.Environment", "System.Threading.Thread",
            "System.Diagnostics.Stopwatch",
        ]);

    private static readonly ImmutableSortedSet<string> HashOrderedTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.Collections.Immutable.ImmutableDictionary", "System.Collections.Immutable.ImmutableDictionary`2",
            "System.Collections.Immutable.ImmutableHashSet", "System.Collections.Immutable.ImmutableHashSet`1",
            "System.Collections.Generic.Dictionary`2", "System.Collections.Generic.HashSet`1",
            "System.Collections.Frozen.FrozenDictionary", "System.Collections.Frozen.FrozenDictionary`2",
            "System.Collections.Frozen.FrozenSet", "System.Collections.Frozen.FrozenSet`1",
            "System.Collections.Concurrent.ConcurrentDictionary`2",
        ]);

    /// <summary>Randomized or hash-grouped LINQ.</summary>
    private static readonly ImmutableSortedSet<string> UnorderedLinqMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["System.Linq.Enumerable::Shuffle", "System.Linq.Enumerable::CountBy", "System.Linq.Enumerable::AggregateBy"]);

    private static readonly ImmutableSortedSet<string> StringOrderMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["System.String::Compare", "System.String::CompareTo"]);

    private static readonly ImmutableSortedSet<string> SortedFactoryTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["System.Collections.Immutable.ImmutableSortedDictionary", "System.Collections.Immutable.ImmutableSortedSet"]);

    private static readonly ImmutableSortedSet<string> SortedCollectionTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.Collections.Immutable.ImmutableSortedDictionary`2", "System.Collections.Immutable.ImmutableSortedSet`1",
            "System.Collections.Immutable.ImmutableSortedDictionary`2+Builder", "System.Collections.Immutable.ImmutableSortedSet`1+Builder",
        ]);

    /// <summary>Members that create a sorted collection or builder, or change its comparer.</summary>
    private static readonly ImmutableSortedSet<string> SortedCreationMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["Empty", "WithComparer", "WithComparers", "ToBuilder", "set_KeyComparer"]);

    private static readonly ImmutableSortedSet<string> UnstableSortMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.Array::Sort", "System.Collections.Generic.List`1::Sort", "System.Collections.Immutable.ImmutableArray`1::Sort",
            "System.Collections.Immutable.ImmutableArray`1+Builder::Sort", "System.Collections.Immutable.ImmutableList`1::Sort",
            "System.Collections.Immutable.ImmutableList`1+Builder::Sort", "System.MemoryExtensions::Sort",
        ]);

    private static readonly ImmutableSortedSet<string> MutableSortedTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["System.Collections.Generic.SortedDictionary`2", "System.Collections.Generic.SortedSet`1", "System.Collections.Generic.SortedList`2"]);

    private static readonly ImmutableSortedSet<string> ComparerSortMembers = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        ["OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending", "Order", "OrderDescending", "Min", "Max", "MinBy", "MaxBy"]);

    private static readonly ImmutableSortedSet<string> BinarySearchTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.Array", "System.MemoryExtensions", "System.Collections.Generic.List`1",
            "System.Collections.Immutable.ImmutableArray", "System.Collections.Immutable.ImmutableArray`1+Builder",
            "System.Collections.Immutable.ImmutableList`1", "System.Collections.Immutable.ImmutableList`1+Builder",
        ]);

    private static readonly ImmutableSortedSet<string> NumericTypes = ImmutableSortedSet.Create(
        StringComparer.Ordinal,
        [
            "System.Byte", "System.SByte", "System.Int16", "System.UInt16", "System.Int32", "System.UInt32", "System.Int64",
            "System.UInt64", "System.Int128", "System.UInt128", "System.IntPtr", "System.UIntPtr", "System.Half",
            "System.Single", "System.Double", "System.Decimal", "System.Numerics.BigInteger",
        ]);

    /// <summary>Every IL rule over one scan, distinct and ordered.</summary>
    public static ImmutableArray<Violation> Evaluate(MetadataScan scan, Assembly assembly) =>
    [
        .. scan.References
            .SelectMany(reference => Check(reference, assembly))
            .DistinctBy(static violation => violation.ToString())
            .OrderBy(static violation => violation.ToString(), StringComparer.Ordinal),
    ];

    private static IEnumerable<Violation> Check(ScannedReference reference, Assembly assembly)
    {
        if (reference.IsLocal || IsLibraryType(reference.TypeName))
        {
            yield break;
        }

        var target = reference.Target;
        var typeName = reference.TypeName;

        // Reference allowlist.
        if (!AllowedTypes.Contains(typeName))
        {
            if (!MemberRestrictedTypes.Contains(typeName))
            {
                yield return Report(Reference, reference, typeName);
            }
            else if (reference.MemberName is not null && !AllowedMembers.Contains(target))
            {
                yield return Report(Reference, reference, target);
            }
        }

        // Ambient APIs, including local-time date members.
        if (AmbientMembers.Contains(target))
        {
            yield return Report(Ambient, reference, target);
        }
        else if (AmbientTypes.Contains(typeName) || IsWithin(typeName, AmbientTypes) || IsAmbientNamespace(typeName))
        {
            var iteratorThreadId = target == "System.Environment::get_CurrentManagedThreadId" && reference.InIteratorStateMachine;
            if (!iteratorThreadId)
            {
                yield return Report(Ambient, reference, reference.MemberName is null ? typeName : target);
            }
        }

        // Hash-ordered collections, unordered LINQ, and every string order but ordinal.
        if (HashOrderedTypes.Contains(typeName) || IsWithin(typeName, HashOrderedTypes))
        {
            yield return Report(Ordering, reference, typeName);
        }

        if (UnorderedLinqMembers.Contains(target) || IsNonOrdinalStringOrder(reference))
        {
            yield return Report(Ordering, reference, target);
        }

        // Sorted collections are created only through SortedKeyed.
        if (reference.Owner != SortedKeyedType && reference.MemberName is not null &&
            (SortedFactoryTypes.Contains(typeName) ||
             (SortedCollectionTypes.Contains(typeName) && SortedCreationMembers.Contains(reference.MemberName))))
        {
            yield return Report(Ordering, reference, target);
        }

        // Unstable sorts, mutable sorted collections, and comparer-less orderings.
        if (UnstableSortMembers.Contains(target))
        {
            yield return Report(Sorting, reference, target);
        }

        if (MutableSortedTypes.Contains(typeName) || IsWithin(typeName, MutableSortedTypes))
        {
            yield return Report(Sorting, reference, typeName);
        }

        if (IsComparerlessSort(reference) || IsComparerlessBinarySearch(reference))
        {
            yield return Report(Sorting, reference, target);
        }

        // Formatting that falls back to the current culture. A record's compiler-generated
        // PrintMembers (its ToString text) is exempt: that text is never hashed, compared, or
        // returned as data. A hand-written PrintMembers is not.
        if (IsProviderlessFormatting(reference) && !IsSynthesizedPrintMembers(reference.Location, assembly))
        {
            yield return Report(Formatting, reference, Describe(reference));
        }

        if (typeName == "System.NotImplementedException")
        {
            yield return Report(NotImplemented, reference, typeName);
        }
    }

    /// <summary>
    /// The static-state rule: outside compiler-generated types, every static field is a readonly,
    /// non-array field of an immutable type.
    /// </summary>
    public static ImmutableArray<Violation> EvaluateStaticState(IEnumerable<Type> types, Assembly library)
    {
        var violations = new List<Violation>();
        foreach (var type in types)
        {
            if (IsCompilerGenerated(type))
            {
                continue;
            }

            var owner = Outermost(type).FullName!;
            foreach (var field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (field.IsLiteral)
                {
                    continue;
                }

                var target = $"{type.FullName}.{field.Name}";
                if (!field.IsInitOnly)
                {
                    violations.Add(new Violation(StaticState, owner, target, $"{target} (not readonly)"));
                }
                else if (field.FieldType.IsArray)
                {
                    violations.Add(new Violation(StaticState, owner, target, $"{target} (array)"));
                }
                else if (!IsImmutable(field.FieldType, library, []))
                {
                    violations.Add(new Violation(StaticState, owner, target, $"{target} (mutable type {field.FieldType})"));
                }
            }
        }

        return [.. violations.OrderBy(static violation => violation.ToString(), StringComparer.Ordinal)];
    }

    public static bool IsCompilerGenerated(Type type)
    {
        for (Type? current = type; current is not null; current = current.DeclaringType)
        {
            if (current.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            {
                return true;
            }
        }

        return false;
    }

    private static Type Outermost(Type type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type;
    }

    /// <summary>
    /// Whether every value of <paramref name="type"/> is immutable. A library type qualifies when
    /// all its instance fields are readonly and immutable; an abstract library type qualifies when
    /// it and every library type derived from it do.
    /// </summary>
    private static bool IsImmutable(Type type, Assembly library, HashSet<Type> visiting)
    {
        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(Regex) ||
            type == typeof(DateTimeOffset) || type == typeof(DateOnly))
        {
            return true;
        }

        if (type.IsArray)
        {
            return false;
        }

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var immutable = definition == typeof(Nullable<>) || definition == typeof(ImmutableArray<>) ||
                definition == typeof(ImmutableList<>) || definition == typeof(ImmutableSortedDictionary<,>) ||
                definition == typeof(ImmutableSortedSet<>);
            if (immutable)
            {
                return type.GetGenericArguments().All(argument => IsImmutable(argument, library, visiting));
            }
        }

        if (type.Assembly != library || !(type.IsSealed || type.IsValueType || type.IsAbstract))
        {
            return false;
        }

        if (!visiting.Add(type))
        {
            return true;
        }

        if (type.IsAbstract && !library.GetTypes()
                .Where(derived => derived != type && type.IsAssignableFrom(derived))
                .All(derived => IsImmutable(derived, library, visiting)))
        {
            return false;
        }

        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!field.IsInitOnly || !IsImmutable(field.FieldType, library, visiting))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static Violation Report(string rule, ScannedReference reference, string target) =>
        new(rule, reference.Owner, reference.Location, target);

    private static bool IsLibraryType(string typeName) =>
        typeName == LibraryNamespace || typeName.StartsWith(LibraryNamespace + ".", StringComparison.Ordinal);

    private static bool IsWithin(string typeName, ImmutableSortedSet<string> types) =>
        types.Any(type => typeName.StartsWith(type + "+", StringComparison.Ordinal));

    private static bool IsAmbientNamespace(string typeName) =>
        typeName.StartsWith("System.IO.File", StringComparison.Ordinal) ||
        typeName.StartsWith("System.IO.Directory", StringComparison.Ordinal) ||
        typeName.StartsWith("System.Net.", StringComparison.Ordinal);

    private static bool HasParameter(ScannedReference reference, string typeName) =>
        reference.ParameterTypes.Any(parameter => parameter.Name == typeName);

    /// <summary>
    /// Every string order but ordinal: any <c>StringComparer</c> member except <c>Ordinal</c>,
    /// <c>string.Compare</c> and <c>CompareTo</c>, the default comparer of a string-like type,
    /// span comparison with a <c>StringComparison</c>, and <c>SequenceCompareTo</c> over chars.
    /// </summary>
    private static bool IsNonOrdinalStringOrder(ScannedReference reference) =>
        (reference.TypeName == "System.StringComparer" && reference.MemberName is not null &&
         reference.MemberName != "get_Ordinal") ||
        StringOrderMembers.Contains(reference.Target) ||
        (reference.Target == "System.Collections.Generic.Comparer`1::get_Default" && reference.TypeArguments.Any(IsOrderSensitive)) ||
        (reference.Target == "System.MemoryExtensions::CompareTo" && HasParameter(reference, "System.StringComparison")) ||
        (reference.Target == "System.MemoryExtensions::SequenceCompareTo" &&
         reference.MethodArguments.Any(static argument => argument.Name == "System.Char"));

    /// <summary>
    /// A LINQ ordering, minimum, or maximum without an <c>IComparer</c> parameter whose key (the
    /// selector's result, or else the element type) is a string, a generic parameter, or a tuple
    /// containing one.
    /// </summary>
    private static bool IsComparerlessSort(ScannedReference reference)
    {
        if (reference.TypeName != "System.Linq.Enumerable" || reference.MemberName is null ||
            !ComparerSortMembers.Contains(reference.MemberName) ||
            HasParameter(reference, "System.Collections.Generic.IComparer`1"))
        {
            return false;
        }

        var selector = reference.ParameterTypes.FirstOrDefault(static parameter => parameter.Name == "System.Func`2");
        var key = selector is not null
            ? selector.Arguments[^1]
            : reference.ParameterTypes.FirstOrDefault()?.Arguments.FirstOrDefault();
        return key is not null && IsOrderSensitive(key);
    }

    /// <summary>A binary search without an <c>IComparer</c> parameter over string-like elements.</summary>
    private static bool IsComparerlessBinarySearch(ScannedReference reference)
    {
        if (reference.MemberName != "BinarySearch" || !BinarySearchTypes.Contains(reference.TypeName) ||
            HasParameter(reference, "System.Collections.Generic.IComparer`1"))
        {
            return false;
        }

        var element = !reference.MethodArguments.IsEmpty ? reference.MethodArguments[0]
            : !reference.TypeArguments.IsEmpty ? reference.TypeArguments[0]
            : null;
        return element is not null && IsOrderSensitive(element);
    }

    private static bool IsOrderSensitive(TypeShape type) => type.Kind switch
    {
        TypeShapeKind.Named when type.Name == "System.String" => true,
        TypeShapeKind.Named when type.Name.StartsWith("System.ValueTuple`", StringComparison.Ordinal) ||
                                 type.Name.StartsWith("System.Tuple`", StringComparison.Ordinal) =>
            type.Arguments.Any(IsOrderSensitive),
        TypeShapeKind.GenericParameter => true,
        _ => false,
    };

    /// <summary>
    /// Formatting without a format provider: <c>ToString</c> on a numeric type,
    /// <c>StringBuilder.Append</c> of a number or object, and the provider-less interpolation
    /// handler constructor.
    /// </summary>
    private static bool IsProviderlessFormatting(ScannedReference reference) =>
        (reference.MemberName == "ToString" && NumericTypes.Contains(reference.TypeName) &&
         !HasParameter(reference, "System.IFormatProvider")) ||
        (reference.Target == "System.Text.StringBuilder::Append" && reference.ParameterTypes.Length == 1 &&
         (NumericTypes.Contains(reference.ParameterTypes[0].Name) || reference.ParameterTypes[0].Name == "System.Object")) ||
        (reference.Target == "System.Runtime.CompilerServices.DefaultInterpolatedStringHandler::.ctor" &&
         !HasParameter(reference, "System.IFormatProvider"));

    /// <summary>Whether a scan location is a <c>PrintMembers</c> method marked <c>[CompilerGenerated]</c>.</summary>
    private static bool IsSynthesizedPrintMembers(string location, Assembly assembly)
    {
        const string suffix = "::PrintMembers";
        if (!location.EndsWith(suffix, StringComparison.Ordinal))
        {
            return false;
        }

        var method = assembly.GetType(location[..^suffix.Length])?.GetMethod(
            "PrintMembers",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        return method is not null && method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false);
    }

    private static string Describe(ScannedReference reference) =>
        $"{reference.Target}({string.Join(", ", reference.ParameterTypes)})";
}
