using System.Globalization;
using System.Reflection;
using Grimoire.GameRules.Engine;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>
/// Pins the library's public types and members to <c>PublicSurface.txt</c>, so every change to
/// what downstream features consume is deliberate and reviewed. After a reviewed change, copy the
/// actual surface from the failure message into the file.
/// </summary>
public sealed class PublicSurfaceTests
{
    private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                          BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void PublicSurfaceMatchesTheCheckedInList()
    {
        var expected = File.Exists(RepositoryPaths.PublicSurface)
            ? File.ReadAllText(RepositoryPaths.PublicSurface).ReplaceLineEndings("\n")
            : string.Empty;
        var actual = string.Join("\n", Describe(typeof(RulesContract).Assembly)) + "\n";

        Assert.True(string.Equals(expected, actual, StringComparison.Ordinal), $"Actual surface:\n{actual}");
    }

    internal static IEnumerable<string> Describe(Assembly assembly)
    {
        foreach (var type in assembly.GetExportedTypes().OrderBy(static type => type.FullName, StringComparer.Ordinal))
        {
            yield return $"{Kind(type)} {Name(type)}{Inheritance(type)}";
            var members = type.GetMembers(Declared)
                .Where(IsVisible)
                .Select(Member)
                .OfType<string>()
                .Order(StringComparer.Ordinal);
            foreach (var member in members)
            {
                yield return $"  {member}";
            }
        }
    }

    private static string Kind(Type type) => type switch
    {
        { IsInterface: true } => "interface",
        { IsEnum: true } => "enum",
        { IsValueType: true } => "struct",
        { IsAbstract: true, IsSealed: true } => "static class",
        { IsAbstract: true } => "abstract class",
        { IsSealed: true } => "sealed class",
        _ => "class",
    };

    private static string Inheritance(Type type)
    {
        var bases = new List<string>();
        if (type.BaseType is { } baseType && baseType != typeof(object) && baseType != typeof(ValueType) && baseType != typeof(Enum))
        {
            bases.Add(Name(baseType));
        }

        bases.AddRange(type.GetInterfaces()
            .Where(static implemented => implemented.IsPublic || implemented.IsNestedPublic)
            .Select(Name)
            .Order(StringComparer.Ordinal));
        return bases.Count == 0 ? string.Empty : $" : {string.Join(", ", bases)}";
    }

    private static bool IsVisible(MemberInfo member) => member switch
    {
        MethodBase method => (method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) &&
                             !(method.IsSpecialName && method is MethodInfo && (method.Name.StartsWith("get_", StringComparison.Ordinal) ||
                                 method.Name.StartsWith("set_", StringComparison.Ordinal) ||
                                 method.Name.StartsWith("add_", StringComparison.Ordinal) ||
                                 method.Name.StartsWith("remove_", StringComparison.Ordinal))),
        FieldInfo field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly,
        PropertyInfo property => property.GetAccessors(nonPublic: true).Any(static accessor =>
            accessor.IsPublic || accessor.IsFamily || accessor.IsFamilyOrAssembly),
        EventInfo => true,
        Type nested => nested.IsNestedPublic || nested.IsNestedFamily || nested.IsNestedFamORAssem,
        _ => false,
    };

    private static string? Member(MemberInfo member) => member switch
    {
        ConstructorInfo constructor => $"{Access(constructor)}{(constructor.IsStatic ? "static " : string.Empty)}.ctor({Parameters(constructor)})",
        MethodInfo method => $"{Access(method)}{Modifiers(method)}{Name(method.ReturnType)} {method.Name}{GenericArguments(method)}({Parameters(method)})",
        FieldInfo field => $"{(field.IsLiteral ? "const " : field.IsStatic ? "static " : string.Empty)}{(field.IsInitOnly ? "readonly " : string.Empty)}{Name(field.FieldType)} {field.Name}{Literal(field)}",
        PropertyInfo property => $"{Name(property.PropertyType)} {property.Name} {{ {Accessors(property)}}}",
        EventInfo eventInfo => $"event {Name(eventInfo.EventHandlerType!)} {eventInfo.Name}",
        Type nested => $"nested {Kind(nested)} {nested.Name}",
        _ => null,
    };

    private static string Access(MethodBase method) => method.IsPublic ? string.Empty : "protected ";

    private static string Modifiers(MethodInfo method)
    {
        if (method.IsStatic)
        {
            return "static ";
        }

        if (method.IsAbstract)
        {
            return "abstract ";
        }

        if (method.IsVirtual && !method.IsFinal)
        {
            return method.GetBaseDefinition() == method ? "virtual " : "override ";
        }

        return method.IsVirtual && method.GetBaseDefinition() != method ? "override " : string.Empty;
    }

    private static string Accessors(PropertyInfo property)
    {
        var accessors = string.Empty;
        if (property.GetMethod is { } getter && (getter.IsPublic || getter.IsFamily))
        {
            accessors += $"{(property.GetMethod.IsStatic ? "static " : string.Empty)}get; ";
        }

        if (property.SetMethod is { } setter && (setter.IsPublic || setter.IsFamily))
        {
            var init = setter.ReturnParameter.GetRequiredCustomModifiers().Any(static modifier => modifier.Name == "IsExternalInit");
            accessors += init ? "init; " : "set; ";
        }

        return accessors;
    }

    private static string Literal(FieldInfo field) => field.IsLiteral
        ? $" = {Convert.ToString(field.GetRawConstantValue(), CultureInfo.InvariantCulture)}"
        : string.Empty;

    private static string GenericArguments(MethodInfo method) => method.IsGenericMethod
        ? $"<{string.Join(", ", method.GetGenericArguments().Select(Name))}>"
        : string.Empty;

    private static string Parameters(MethodBase method) => string.Join(", ", method.GetParameters().Select(static parameter =>
    {
        var prefix = parameter.IsDefined(typeof(ParamArrayAttribute)) ||
                     parameter.GetCustomAttributes().Any(static attribute => attribute.GetType().Name == "ParamCollectionAttribute")
            ? "params "
            : parameter.IsOut ? "out " : parameter.ParameterType.IsByRef ? "ref " : string.Empty;
        return $"{prefix}{Name(parameter.ParameterType)} {parameter.Name}";
    }));

    private static string Name(Type type)
    {
        if (type.IsByRef)
        {
            return Name(type.GetElementType()!);
        }

        if (type.IsArray)
        {
            return $"{Name(type.GetElementType()!)}[]";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        var name = type.IsNested ? $"{Name(type.DeclaringType!)}.{type.Name}" : $"{type.Namespace}.{type.Name}";
        if (!type.IsGenericType)
        {
            return name;
        }

        var tick = name.IndexOf('`', StringComparison.Ordinal);
        var arguments = type.GetGenericArguments();
        if (type.IsNested && type.DeclaringType!.IsGenericType)
        {
            arguments = arguments[type.DeclaringType.GetGenericArguments().Length..];
        }

        return tick < 0 ? name : $"{name[..tick]}<{string.Join(", ", arguments.Select(Name))}>";
    }
}
