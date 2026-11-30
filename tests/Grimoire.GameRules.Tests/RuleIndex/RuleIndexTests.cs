using System.Reflection;
using Xunit.v3;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// Every engine behavior test declares the rules it checks or that it checks a library contract,
/// never both, and every declared number has the form of a rule number. The checks are functions
/// over a method list and a scope namespace, so each probe below proves its check fires.
/// </summary>
public sealed class RuleIndexTests(ITestOutputHelper output)
{
    /// <summary>The namespace whose tests must all be classified.</summary>
    public const string EngineNamespace = "Grimoire.GameRules.Tests.Engine";

    [Fact]
    public void EveryEngineTestIsClassifiedWithWellFormedRuleNumbers()
    {
        var methods = TestMethods(typeof(RuleIndexTests).Assembly);
        var failures = MalformedOrRepeatedNumbers(methods)
            .Concat(UnclassifiedOrDoublyClassified(methods, EngineNamespace))
            .Concat(ContractsOutsideScope(methods, EngineNamespace))
            .Concat(RuleNamedTraits(TraitOwners(typeof(RuleIndexTests).Assembly)))
            .ToList();

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        var ruleTagged = methods.Count(static method => method.GetCustomAttributes<RuleAttribute>().Any());
        var contracts = methods.Count(static method => method.GetCustomAttribute<LibraryContractAttribute>() is not null);
        output.WriteLine($"rule-tagged tests {ruleTagged}");
        output.WriteLine($"library-contract tests {contracts}");
        output.WriteLine($"distinct declared rule numbers {DeclaredNumbers(methods).Count}");
    }

    [Fact]
    public void TheNumberCheckNamesEveryMalformedAndRepeatedNumber()
    {
        var failures = MalformedOrRepeatedNumbers(ProbeMethods(typeof(Probes.Engine.InScopeProbes)));

        Assert.Equal(
            [
                $"{ProbeName("Malformed")} declares a malformed rule number '704.5G'",
                $"{ProbeName("Malformed")} declares a malformed rule number '7045'",
                $"{ProbeName("Repeated")} declares rule 704.5g more than once",
            ],
            failures);
    }

    [Fact]
    public void TheClassificationCheckNamesEveryUnclassifiedAndDoublyClassifiedTest()
    {
        var failures = UnclassifiedOrDoublyClassified(
            ProbeMethods(typeof(Probes.Engine.InScopeProbes)).Concat(ProbeMethods(typeof(Probes.OutOfScopeProbes))).Concat(ProbeMethods(typeof(Probes.EngineSibling.SiblingProbes))).ToList(),
            typeof(Probes.Engine.InScopeProbes).Namespace!);

        Assert.Equal(
            [
                $"{ProbeName("Both")} declares rule numbers and a library contract",
                $"{ProbeName("Unclassified")} declares no rule number and no library contract",
            ],
            failures);
    }

    [Fact]
    public void TheScopeCheckNamesEveryLibraryContractOutsideTheEngineNamespace()
    {
        var failures = ContractsOutsideScope(
            ProbeMethods(typeof(Probes.Engine.InScopeProbes)).Concat(ProbeMethods(typeof(Probes.OutOfScopeProbes))).Concat(ProbeMethods(typeof(Probes.EngineSibling.SiblingProbes))).ToList(),
            typeof(Probes.Engine.InScopeProbes).Namespace!);

        Assert.Equal(
            [
                $"{typeof(Probes.EngineSibling.SiblingProbes).FullName}.Contract declares a library contract outside {typeof(Probes.Engine.InScopeProbes).Namespace}",
                $"{typeof(Probes.OutOfScopeProbes).FullName}.Contract declares a library contract outside {typeof(Probes.Engine.InScopeProbes).Namespace}",
            ],
            failures);
    }

    [Fact]
    public void TheTraitCheckNamesEveryPlainRuleTrait()
    {
        var failures = RuleNamedTraits(
        [
            ("assembly Probe", new TraitAttribute("Rule", "704")),
            ("class Probe", new TraitAttribute("Category", "slow")),
            ("method Probe.Test", new TraitAttribute("Rule", "none")),
            ("method Probe.Lower", new TraitAttribute("rule", "704")),
        ]);

        Assert.Equal(
            [
                "assembly Probe carries a plain Rule trait; use [Rule] or [LibraryContract]",
                "method Probe.Lower carries a plain Rule trait; use [Rule] or [LibraryContract]",
                "method Probe.Test carries a plain Rule trait; use [Rule] or [LibraryContract]",
            ],
            failures);
    }

    [Fact]
    public void TheTraitCollectorReadsTheAssemblyAClassAndItsMethods()
    {
        var owners = TraitOwners(typeof(RuleIndexTests).Assembly, [typeof(Probes.TraitProbes)]).ToList();

        Assert.Contains(owners, static pair => pair.Owner == "assembly Grimoire.GameRules.Tests");
        Assert.Contains(owners, static pair => pair.Owner == $"class {typeof(Probes.TraitProbes).FullName}" && pair.Attribute is TraitAttribute { Name: "Probe", Value: "class" });
        Assert.Contains(owners, static pair => pair.Owner == $"method {typeof(Probes.TraitProbes).FullName}.Method" && pair.Attribute is TraitAttribute { Name: "Probe", Value: "method" });
    }

    /// <summary>Every fact and theory in <paramref name="assembly"/>, of any visibility, ordinal by full name.</summary>
    internal static IReadOnlyList<MethodInfo> TestMethods(Assembly assembly) =>
        [.. assembly.GetTypes()
            .SelectMany(AllMethods)
            .Where(static method => method.GetCustomAttributes().OfType<IFactAttribute>().Any())
            .OrderBy(FullName, StringComparer.Ordinal)];

    /// <summary>Every rule number the given methods declare, malformed ones included.</summary>
    internal static IReadOnlySet<string> DeclaredNumbers(IEnumerable<MethodInfo> methods) =>
        methods.SelectMany(static method => method.GetCustomAttributes<RuleAttribute>())
            .Select(static rule => rule.Number)
            .ToHashSet(StringComparer.Ordinal);

    internal static string FullName(MethodInfo method) => $"{method.DeclaringType!.FullName}.{method.Name}";

    internal static IReadOnlyList<string> MalformedOrRepeatedNumbers(IEnumerable<MethodInfo> methods) =>
        [.. methods.SelectMany(static method =>
        {
            var numbers = method.GetCustomAttributes<RuleAttribute>().Select(static rule => rule.Number).ToList();
            var malformed = numbers.Where(static number => !RuleNumbers.IsValid(number))
                .Order(StringComparer.Ordinal)
                .Select(number => $"{FullName(method)} declares a malformed rule number '{number}'");
            var repeated = numbers.GroupBy(static number => number, StringComparer.Ordinal)
                .Where(static group => group.Count() > 1)
                .Select(static group => group.Key)
                .Order(StringComparer.Ordinal)
                .Select(number => $"{FullName(method)} declares rule {number} more than once");
            return malformed.Concat(repeated);
        }).Order(StringComparer.Ordinal)];

    internal static IReadOnlyList<string> UnclassifiedOrDoublyClassified(IEnumerable<MethodInfo> methods, string scope) =>
        [.. methods.Where(method => InScope(method, scope))
            .Select(static method =>
            {
                var rules = method.GetCustomAttributes<RuleAttribute>().Any();
                var contract = method.GetCustomAttribute<LibraryContractAttribute>() is not null;
                return (rules, contract) switch
                {
                    (true, true) => $"{FullName(method)} declares rule numbers and a library contract",
                    (false, false) => $"{FullName(method)} declares no rule number and no library contract",
                    _ => null,
                };
            })
            .OfType<string>()
            .Order(StringComparer.Ordinal)];

    internal static IReadOnlyList<string> ContractsOutsideScope(IEnumerable<MethodInfo> methods, string scope) =>
        [.. methods.Where(method => !InScope(method, scope) && method.GetCustomAttribute<LibraryContractAttribute>() is not null)
            .Select(method => $"{FullName(method)} declares a library contract outside {scope}")
            .Order(StringComparer.Ordinal)];

    /// <summary>Owners carrying an xUnit <see cref="TraitAttribute"/> named <c>Rule</c>.</summary>
    internal static IReadOnlyList<string> RuleNamedTraits(IEnumerable<(string Owner, Attribute Attribute)> attributes) =>
        [.. attributes.Where(static pair => pair.Attribute is TraitAttribute trait && string.Equals(trait.Name, RuleAttribute.TraitName, StringComparison.OrdinalIgnoreCase))
            .Select(static pair => $"{pair.Owner} carries a plain Rule trait; use [Rule] or [LibraryContract]")
            .Order(StringComparer.Ordinal)];

    /// <summary>Every attribute on the assembly, its types, and their methods, with its owner.</summary>
    internal static IEnumerable<(string Owner, Attribute Attribute)> TraitOwners(Assembly assembly) =>
        TraitOwners(assembly, assembly.GetTypes());

    /// <summary>Every attribute on the assembly, the given types, and their methods, with its owner.</summary>
    internal static IEnumerable<(string Owner, Attribute Attribute)> TraitOwners(Assembly assembly, IEnumerable<Type> types) =>
        assembly.GetCustomAttributes().Select(attribute => ($"assembly {assembly.GetName().Name}", attribute))
            .Concat(types.SelectMany(static type => type.GetCustomAttributes(inherit: false).OfType<Attribute>()
                .Select(attribute => ($"class {type.FullName}", attribute))))
            .Concat(types.SelectMany(AllMethods).SelectMany(static method => method.GetCustomAttributes()
                .Select(attribute => ($"method {FullName(method)}", attribute))));

    private static bool InScope(MethodInfo method, string scope)
    {
        var name = method.DeclaringType!.Namespace ?? string.Empty;
        return name == scope || name.StartsWith(scope + ".", StringComparison.Ordinal);
    }

    private static IEnumerable<MethodInfo> AllMethods(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);

    private static IReadOnlyList<MethodInfo> ProbeMethods(Type type) =>
        [.. type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .OrderBy(FullName, StringComparer.Ordinal)];

    private static string ProbeName(string method) => $"{typeof(Probes.Engine.InScopeProbes).FullName}.{method}";
}
