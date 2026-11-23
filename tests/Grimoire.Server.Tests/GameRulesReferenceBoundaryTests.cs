using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using ArchUnitNET.Domain;
using ArchUnitNET.Fluent.Syntax.Elements.Types;
using ArchUnitNET.Loader;
using Grimoire.GameRules.Engine;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ReflectionAssembly = System.Reflection.Assembly;
using ReflectionType = System.Type;

namespace Grimoire.Server.Tests;

/// <summary>
/// Only the Decks and Playtesting features may reference the pure rules library, in signatures
/// or in method bodies (including async and iterator state machines and top-level statements).
/// The server has no reference yet, so the server rules pass trivially until a feature adds one;
/// the probe namespace proves the rules report a disallowed consumer.
/// </summary>
public sealed class GameRulesReferenceBoundaryTests
{
    private const string LibraryNamespace = "Grimoire.GameRules";
    private const string ServerFeatures = "Grimoire.Server.Features";
    private const string ProbeRoot = "Grimoire.Server.Tests.GameRulesReferenceProbes";
    private const string ProbeFeatures = $"{ProbeRoot}.Features";
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;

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

    [Fact]
    public void OnlyDecksAndPlaytestingReferenceTheGameRulesLibrary()
    {
        Assert.NotEmpty(LibraryTypes().GetObjects(ServerArchitecture));

        Assert.Empty(FindSignatureViolations(
            ServerArchitecture,
            ServerFeatures,
            static fullName => fullName.StartsWith("Grimoire.Server.", StringComparison.Ordinal)));
    }

    [Fact]
    public void OnlyDecksAndPlaytestingReferenceTheGameRulesLibraryInMethodBodies()
    {
        Assert.NotEmpty(Library.GetTypes());
        Assert.Contains(ServerAssembly.GetTypes(), static type => type is { Name: "Program", Namespace: null });

        Assert.Empty(FindMethodBodyViolations(ServerAssembly.GetTypes(), ServerFeatures));
    }

    [Fact]
    public void SignatureRuleReportsExactlyTheProbeViolation()
    {
        Assert.NotEmpty(LibraryTypes().GetObjects(ProbeArchitecture));

        Assert.Equal(
            [$"{ProbeFeatures}.Catalog.CatalogGameRulesConsumer"],
            FindSignatureViolations(
                ProbeArchitecture,
                ProbeFeatures,
                static fullName => fullName.StartsWith($"{ProbeRoot}.", StringComparison.Ordinal)));
    }

    [Fact]
    public void MethodBodyRuleReportsExactlyTheProbeViolations()
    {
        var probeTypes = ProbeAssembly.GetTypes().Where(static type =>
            type.FullName?.StartsWith($"{ProbeRoot}.", StringComparison.Ordinal) == true);

        Assert.Equal(
            [
                $"{ProbeFeatures}.Catalog.CatalogAsyncGameRulesConsumer",
                $"{ProbeFeatures}.Catalog.CatalogGameRulesConsumer",
            ],
            FindMethodBodyViolations(probeTypes, ProbeFeatures));
    }

    private static GivenTypesConjunction LibraryTypes() =>
        Types(true).That().ResideInNamespaceMatching(NamespacePattern(LibraryNamespace));

    private static string[] FindSignatureViolations(Architecture architecture, string featureRoot, Func<string, bool> inScope)
    {
        var rule = Types()
            .That()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{featureRoot}.Decks"))
            .And()
            .DoNotResideInNamespaceMatching(NamespacePattern($"{featureRoot}.Playtesting"))
            .Should()
            .NotDependOnAny(LibraryTypes())
            .Because("only Decks and Playtesting consume the pure rules library");

        return
        [
            .. rule.Evaluate(architecture)
                .Where(static result => !result.Passed)
                .Select(static result => result.EvaluatedObject is IHasName subject ? subject.FullName : "<no subject>")
                .Where(inScope)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The outermost types outside Decks and Playtesting that reach a library type through their
    /// base type, interfaces, fields, properties, method signatures, locals, or any type, field,
    /// or method operand in their IL. Nested compiler-generated types count against their
    /// outermost type.
    /// </summary>
    private static string[] FindMethodBodyViolations(IEnumerable<ReflectionType> types, string featureRoot)
    {
        var violations = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var type in types)
        {
            var owner = type;
            while (owner.DeclaringType is not null)
            {
                owner = owner.DeclaringType;
            }

            if (IsNamespaceWithin(owner.Namespace, $"{featureRoot}.Decks") ||
                IsNamespaceWithin(owner.Namespace, $"{featureRoot}.Playtesting"))
            {
                continue;
            }

            if (ReferencedTypes(type).SelectMany(ExpandType).Any(static reference => IsNamespaceWithin(reference.Namespace, LibraryNamespace)))
            {
                violations.Add(owner.FullName ?? owner.Name);
            }
        }

        return [.. violations];
    }

    private static List<ReflectionType> ReferencedTypes(ReflectionType type)
    {
        var referenced = new List<ReflectionType>();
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
                        referenced.Add(field.DeclaringType!);
                        referenced.Add(field.FieldType);
                        break;
                    case MethodBase callee:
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

        return referenced;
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
