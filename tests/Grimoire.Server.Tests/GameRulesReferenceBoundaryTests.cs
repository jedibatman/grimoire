using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ReflectionAssembly = System.Reflection.Assembly;
using ReflectionType = System.Type;

namespace Grimoire.Server.Tests;

/// <summary>
/// Only the Catalog, Decks, and Playtesting features may reference the pure rules library, in
/// signatures or in method bodies (including async and iterator state machines and top-level
/// statements), and Catalog only through its read surface: the support manifest model without
/// <c>Assess</c> or <c>FromRows</c>, the card facts and face records it may construct,
/// <see cref="CapabilityBundle.Decide"/> and its decision, the published reason sets, and member
/// reads of the public types reachable from those members' signatures. No server type may
/// reference the manifest's row builders. The probe namespace proves each rule reports exactly
/// its probe violations.
/// </summary>
public sealed class GameRulesReferenceBoundaryTests
{
    private const string LibraryNamespace = "Grimoire.GameRules";
    private const string ServerFeatures = "Grimoire.Server.Features";
    private const string ProbeRoot = "Grimoire.Server.Tests.GameRulesReferenceProbes";
    private const string ProbeFeatures = $"{ProbeRoot}.Features";
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;
    private const BindingFlags PublicMembers = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;

    private static readonly ReflectionAssembly Library = typeof(RulesContract).Assembly;
    private static readonly ReflectionAssembly ServerAssembly = typeof(Program).Assembly;
    private static readonly ReflectionAssembly ProbeAssembly = typeof(GameRulesReferenceBoundaryTests).Assembly;
    private static readonly Architecture ServerArchitecture = new ArchLoader()
        .LoadAssemblies(ServerAssembly, Library)
        .Build();
    private static readonly Architecture ProbeArchitecture = new ArchLoader()
        .LoadAssemblies(ProbeAssembly, Library)
        .Build();
    private static readonly OpCode[] OneByteOpCodes = OpCodeTable(twoByte: false);
    private static readonly OpCode[] TwoByteOpCodes = OpCodeTable(twoByte: true);

    /// <summary>The records Catalog may construct, copy, and initialize.</summary>
    private static readonly ReflectionType[] CatalogConstructible = [typeof(CatalogCardFacts), typeof(CatalogCardFace)];

    /// <summary>The published reason sets, of which Catalog may read only <c>All</c>.</summary>
    private static readonly ReflectionType[] ReasonSets =
        [typeof(CapabilityUnsupportedReasons), typeof(SupportTierReasons), typeof(CompilationReasons)];

    /// <summary>The manifest members outside the read surface.</summary>
    private static readonly string[] ExcludedManifestMembers = [nameof(SupportManifest.Assess), nameof(SupportManifest.FromRows)];

    /// <summary>
    /// The library types Catalog may name: the read surface's types, and every public type reachable
    /// from those members' signatures, which it may only read.
    /// </summary>
    private static readonly HashSet<ReflectionType> CatalogReadTypes = ReadSurfaceTypes();

    [Fact]
    public void OnlyCatalogDecksAndPlaytestingReferenceTheGameRulesLibrary()
    {
        Assert.NotEmpty(LibraryTypes().GetObjects(ServerArchitecture));

        Assert.Empty(FindSignatureViolations(
            ServerArchitecture,
            ServerFeatures,
            static fullName => fullName.StartsWith("Grimoire.Server.", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyCatalogDecksAndPlaytestingReferenceTheGameRulesLibraryInMethodBodies()
    {
        Assert.NotEmpty(Library.GetTypes());
        Assert.Contains(ServerAssembly.GetTypes(), static type => type is { Name: "Program", Namespace: null });
        Assert.Contains(ServerAssembly.GetTypes(), static type =>
            IsNamespaceWithin(type.Namespace, $"{ServerFeatures}.Catalog") &&
            References(type).Types.SelectMany(ExpandType).Any(static reference => IsNamespaceWithin(reference.Namespace, LibraryNamespace)));

        Assert.Empty(FindMethodBodyViolations(ServerAssembly.GetTypes(), ServerFeatures));
    }

    [Fact]
    public void NoServerTypeReferencesTheSupportManifestRowBuilders()
    {
        Assert.Empty(FindRowBuilderReferences(ServerAssembly.GetTypes()));
    }

    /// <summary>
    /// The read surface reaches the decision's assessment and capability, so Catalog may read
    /// them; it does not reach the row builders or the engine.
    /// </summary>
    [Fact]
    public void TheCatalogReadSurfaceReachesItsSignaturesTypes()
    {
        Assert.Superset(
            new HashSet<ReflectionType>
            {
                typeof(SupportManifest), typeof(SupportManifestParse), typeof(SupportManifestAvailability), typeof(SupportManifestHeader),
                typeof(SupportManifestRow), typeof(CatalogCardFacts), typeof(CatalogCardFace), typeof(CapabilityBundle),
                typeof(CardSupportDecision), typeof(SupportAssessment), typeof(SupportAssessmentState), typeof(CardCapability),
                typeof(SupportStatus),
            },
            CatalogReadTypes);
        Assert.DoesNotContain(typeof(SupportManifestRows), CatalogReadTypes);
        Assert.DoesNotContain(typeof(RulesContract), CatalogReadTypes);
        Assert.DoesNotContain(typeof(Format), CatalogReadTypes);
    }

    [Fact]
    public void SignatureRuleReportsExactlyTheProbeViolations()
    {
        Assert.NotEmpty(LibraryTypes().GetObjects(ProbeArchitecture));

        Assert.Equal(
            [
                $"{ProbeFeatures}.Catalog.CatalogGameRulesConsumer",
                $"{ProbeFeatures}.Collection.CollectionSupportManifestConsumer",
            ],
            FindSignatureViolations(
                ProbeArchitecture,
                ProbeFeatures,
                static fullName => fullName.StartsWith($"{ProbeRoot}.", StringComparison.Ordinal)));
    }

    [Fact]
    public void MethodBodyRuleReportsExactlyTheProbeViolations()
    {
        Assert.Equal(
            [
                $"{ProbeFeatures}.Catalog.CatalogAssessConsumer",
                $"{ProbeFeatures}.Catalog.CatalogAsyncGameRulesConsumer",
                $"{ProbeFeatures}.Catalog.CatalogBundleCompiler",
                $"{ProbeFeatures}.Catalog.CatalogCapabilityConstructor",
                $"{ProbeFeatures}.Catalog.CatalogGameRulesConsumer",
                $"{ProbeFeatures}.Collection.CollectionSupportManifestConsumer",
            ],
            FindMethodBodyViolations(ProbeTypes(), ProbeFeatures));
    }

    [Fact]
    public void RowBuilderRuleReportsExactlyTheProbeViolation()
    {
        Assert.Equal([$"{ProbeFeatures}.Decks.DecksSupportRowsConsumer"], FindRowBuilderReferences(ProbeTypes()));
    }

    private static IEnumerable<ReflectionType> ProbeTypes() => ProbeAssembly.GetTypes().Where(static type =>
        type.FullName?.StartsWith($"{ProbeRoot}.", StringComparison.Ordinal) == true);

    private static GivenTypesConjunction LibraryTypes() =>
        Types(true).That().ResideInNamespaceMatching(NamespacePattern(LibraryNamespace));

    /// <summary>
    /// Types outside Catalog, Decks, and Playtesting that depend on any library type, and Catalog
    /// types that depend on a library type outside its read surface.
    /// </summary>
    private static string[] FindSignatureViolations(Architecture architecture, string featureRoot, Func<string, bool> inScope)
    {
        var rule = Types()
            .That()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{featureRoot}.Catalog"))
            .And()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{featureRoot}.Decks"))
            .And()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{featureRoot}.Playtesting"))
            .Should()
            .NotDependOnAny(LibraryTypes())
            .Because("only Catalog, Decks, and Playtesting consume the pure rules library");
        var readTypes = CatalogReadTypes.Select(static type => type.FullName!).ToHashSet(StringComparer.Ordinal);
        var catalog = architecture.Types
            .Where(type => IsNamespaceWithin(type.Namespace?.FullName, $"{featureRoot}.Catalog"))
            .Where(type => type.Dependencies.Any(dependency =>
                IsNamespaceWithin(dependency.Target.Namespace?.FullName, LibraryNamespace) &&
                !readTypes.Contains(dependency.Target.FullName.Replace('/', '+'))))
            .Select(static type => type.FullName);

        return
        [
            .. rule.Evaluate(architecture)
                .Where(static result => !result.Passed)
                .Select(static result => result.EvaluatedObject is IHasName subject ? subject.FullName : "<no subject>")
                .Concat(catalog)
                .Where(inScope)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The outermost types that reach a library type through their base type, interfaces, fields,
    /// properties, method signatures, locals, or any type, field, or method operand in their IL,
    /// outside Catalog, Decks, and Playtesting; and the outermost Catalog types that reach a library
    /// type outside the read surface or a library member the read surface does not admit. Nested
    /// compiler-generated types count against their outermost type.
    /// </summary>
    private static string[] FindMethodBodyViolations(IEnumerable<ReflectionType> types, string featureRoot)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var owner = Outermost(type);
            if (IsNamespaceWithin(owner.Namespace, $"{featureRoot}.Decks") ||
                IsNamespaceWithin(owner.Namespace, $"{featureRoot}.Playtesting"))
            {
                continue;
            }

            var references = References(type);
            var library = references.Types.SelectMany(ExpandType).Where(static reference => IsNamespaceWithin(reference.Namespace, LibraryNamespace));
            var violates = IsNamespaceWithin(owner.Namespace, $"{featureRoot}.Catalog")
                ? library.Any(static reference => !reference.HasElementType && !CatalogReadTypes.Contains(Definition(reference))) ||
                  references.Members.Any(static member => !CatalogMayUse(member))
                : library.Any();
            if (violates)
            {
                violations.Add(owner.FullName ?? owner.Name);
            }
        }

        return [.. violations];
    }

    /// <summary>The outermost types that reference <see cref="SupportManifestRows"/> or <see cref="SupportManifest.FromRows"/>.</summary>
    private static string[] FindRowBuilderReferences(IEnumerable<ReflectionType> types)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var references = References(type);
            if (references.Types.SelectMany(ExpandType).Contains(typeof(SupportManifestRows)) ||
                references.Members.Any(static member =>
                    member.DeclaringType == typeof(SupportManifest) && member.Name == nameof(SupportManifest.FromRows)))
            {
                var owner = Outermost(type);
                violations.Add(owner.FullName ?? owner.Name);
            }
        }

        return [.. violations];
    }

    /// <summary>
    /// Whether a Catalog type may use <paramref name="member"/>: any member that is not the
    /// library's; any member of the constructible records; the manifest model's members but
    /// <c>Assess</c>, <c>FromRows</c>, and constructors; <see cref="CapabilityBundle.Decide"/>; a
    /// reason set's <c>All</c>; and the instance reads of a reachable type, never a constructor,
    /// copy, setter, or static member.
    /// </summary>
    private static bool CatalogMayUse(MemberInfo member)
    {
        if (member.DeclaringType is not { } declaring || !IsNamespaceWithin(declaring.Namespace, LibraryNamespace))
        {
            return true;
        }

        if (CatalogConstructible.Contains(declaring))
        {
            return true;
        }

        if (member is ConstructorInfo ||
            member.Name == "<Clone>$" ||
            member.Name.StartsWith("set_", StringComparison.Ordinal))
        {
            return false;
        }

        if (declaring == typeof(SupportManifest))
        {
            return !ExcludedManifestMembers.Contains(member.Name, StringComparer.Ordinal);
        }

        if (declaring == typeof(SupportManifestParse))
        {
            return true;
        }

        if (declaring == typeof(CapabilityBundle))
        {
            return member.Name == nameof(CapabilityBundle.Decide);
        }

        if (ReasonSets.Contains(declaring))
        {
            return member.Name is "get_All";
        }

        return CatalogReadTypes.Contains(declaring) && member switch
        {
            MethodBase method => !method.IsStatic,
            FieldInfo field => !field.IsStatic,
            _ => false,
        };
    }

    /// <summary>
    /// The read surface's types, and every library type reachable from the public signatures of the
    /// surface's members and, recursively, of the reachable types' public instance members, base
    /// types, and interfaces.
    /// </summary>
    private static HashSet<ReflectionType> ReadSurfaceTypes()
    {
        var surface = new List<MemberInfo>();
        surface.AddRange(typeof(SupportManifest).GetMembers(PublicMembers)
            .Where(static member => !ExcludedManifestMembers.Contains(member.Name, StringComparer.Ordinal)));
        surface.AddRange(typeof(SupportManifestParse).GetMembers(PublicMembers));
        surface.AddRange(CatalogConstructible.SelectMany(static type => type.GetMembers(PublicMembers)));
        surface.Add(typeof(CapabilityBundle).GetMethod(nameof(CapabilityBundle.Decide))!);
        surface.AddRange(ReasonSets.Select(static type => type.GetProperty("All")!));

        var reached = new HashSet<ReflectionType>
        {
            typeof(SupportManifest), typeof(SupportManifestParse), typeof(CapabilityBundle),
        };
        foreach (var type in CatalogConstructible.Concat(ReasonSets))
        {
            reached.Add(type);
        }

        var pending = new Queue<ReflectionType>(surface.SelectMany(SignatureTypes));
        while (pending.TryDequeue(out var next))
        {
            foreach (var type in ExpandType(next).Select(Definition))
            {
                if (!IsNamespaceWithin(type.Namespace, LibraryNamespace) || !type.IsVisible || !reached.Add(type))
                {
                    continue;
                }

                var members = type.GetMembers(BindingFlags.Public | BindingFlags.Instance).SelectMany(SignatureTypes);
                var bases = type.BaseType is { } baseType ? [baseType, .. type.GetInterfaces()] : type.GetInterfaces();
                foreach (var reference in members.Concat(bases))
                {
                    pending.Enqueue(reference);
                }
            }
        }

        return reached;
    }

    /// <summary>The types a public member's signature names.</summary>
    private static IEnumerable<ReflectionType> SignatureTypes(MemberInfo member) => member switch
    {
        PropertyInfo property => [property.PropertyType],
        FieldInfo field => [field.FieldType],
        MethodInfo method => [method.ReturnType, .. method.GetParameters().Select(static parameter => parameter.ParameterType)],
        _ => [],
    };

    private static ReflectionType Definition(ReflectionType type) =>
        type.IsGenericType && !type.IsGenericTypeDefinition ? type.GetGenericTypeDefinition() : type;

    private static ReflectionType Outermost(ReflectionType type)
    {
        var owner = type;
        while (owner.DeclaringType is not null)
        {
            owner = owner.DeclaringType;
        }

        return owner;
    }

    /// <summary>
    /// The types <paramref name="type"/> names in its base type, interfaces, fields, properties,
    /// method signatures, locals, and IL operands, and the fields and methods its IL references.
    /// </summary>
    private static (List<ReflectionType> Types, List<MemberInfo> Members) References(ReflectionType type)
    {
        var referenced = new List<ReflectionType>();
        var members = new List<MemberInfo>();
        if (type.BaseType is { } baseType)
        {
            referenced.Add(baseType);
        }

        referenced.AddRange(type.GetInterfaces());
        referenced.AddRange(type.GetFields(Declared).Select(static field => field.FieldType));
        referenced.AddRange(type.GetProperties(Declared).Select(static property => property.PropertyType));

        foreach (var method in type.GetMethods(Declared).Cast<MethodBase>().Concat(type.GetConstructors(Declared)))
        {
            if (method is MethodInfo info)
            {
                referenced.Add(info.ReturnType);
            }

            referenced.AddRange(method.GetParameters().Select(static parameter => parameter.ParameterType));
            var body = method.GetMethodBody();
            if (body is null)
            {
                continue;
            }

            referenced.AddRange(body.LocalVariables.Select(static local => local.LocalType));
            foreach (var token in MemberTokens(body.GetILAsByteArray()!))
            {
                MemberInfo? member;
                try
                {
                    member = method.Module.ResolveMember(
                        token,
                        type.IsGenericType ? type.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                switch (member)
                {
                    case ReflectionType operand:
                        referenced.Add(operand);
                        break;
                    case FieldInfo field:
                        members.Add(field);
                        referenced.Add(field.DeclaringType!);
                        referenced.Add(field.FieldType);
                        break;
                    case MethodBase callee:
                        members.Add(callee);
                        if (callee.DeclaringType is { } declaringType)
                        {
                            referenced.Add(declaringType);
                        }

                        if (callee.IsGenericMethod)
                        {
                            referenced.AddRange(callee.GetGenericArguments());
                        }

                        break;
                }
            }
        }

        return (referenced, members);
    }

    /// <summary>A type with its element type and generic arguments, recursively.</summary>
    private static IEnumerable<ReflectionType> ExpandType(ReflectionType type)
    {
        yield return type;
        if (type.HasElementType)
        {
            foreach (var element in ExpandType(type.GetElementType()!))
            {
                yield return element;
            }
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            foreach (var argument in type.GetGenericArguments().SelectMany(ExpandType))
            {
                yield return argument;
            }
        }
    }

    /// <summary>Every type, field, method, and member-token operand in <paramref name="il"/>.</summary>
    private static IEnumerable<int> MemberTokens(byte[] il)
    {
        var offset = 0;
        while (offset < il.Length)
        {
            var opCode = il[offset] == 0xFE
                ? TwoByteOpCodes[il[offset + 1]]
                : OneByteOpCodes[il[offset]];
            offset += opCode.Size;

            switch (opCode.OperandType)
            {
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                    yield return BitConverter.ToInt32(il, offset);
                    offset += 4;
                    break;
                case OperandType.InlineSwitch:
                    offset += 4 + (4 * BitConverter.ToInt32(il, offset));
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                default:
                    offset += 4;
                    break;
            }
        }
    }

    private static OpCode[] OpCodeTable(bool twoByte)
    {
        var table = new OpCode[256];
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var opCode = (OpCode)field.GetValue(null)!;
            if ((opCode.Size == 2) == twoByte)
            {
                table[(ushort)opCode.Value & 0xFF] = opCode;
            }
        }

        return table;
    }

    private static bool IsNamespaceWithin(string? namespaceName, string rootNamespace) =>
        namespaceName is not null &&
        (namespaceName.Equals(rootNamespace, StringComparison.Ordinal) ||
         namespaceName.StartsWith($"{rootNamespace}.", StringComparison.Ordinal));

    private static string NamespacePattern(string rootNamespace) => $"^{Regex.Escape(rootNamespace)}(?:\\..*)?$";
}
