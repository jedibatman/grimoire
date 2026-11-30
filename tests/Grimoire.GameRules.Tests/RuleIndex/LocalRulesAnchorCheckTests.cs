using Grimoire.GameRules.Tests.Architecture;
using static Grimoire.GameRules.Tests.RuleIndex.LocalRulesAnchorCheck;

namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>
/// The explicit local rules anchor check. It reads an owner-downloaded Comprehensive Rules text
/// file under the ignored <c>.tmp/catalog-imports/</c>, so the default run, <c>pnpm validate</c>, and
/// CI never run it. The procedure is in <c>scripts/rules-coverage/README.md</c>, "Local Rules Reference".
/// </summary>
public sealed class LocalRulesAnchorCheckTests(ITestOutputHelper output)
{
    [Fact(Explicit = true)]
    public void EveryAnchorAndDeclaredRuleExistsInTheLocalEdition()
    {
        var current = ReadOrSkip(FileVariable, EditionVariable);
        WriteLines(Summary("current", current));

        var wanted = WantedNumbers();
        var missing = Missing(current, wanted);
        output.WriteLine($"checked numbers {wanted.Select(static pair => pair.Number).Distinct(StringComparer.Ordinal).Count()}");
        WriteLines(missing);
        Assert.True(missing.Count == 0, $"{missing.Count} numbers are missing from the local edition:{Environment.NewLine}{string.Join(Environment.NewLine, missing)}");
    }

    [Fact(Explicit = true)]
    public void ChangedAnchorsBetweenTwoLocalEditions()
    {
        SkipUnlessSet(PreviousFileVariable);
        var current = ReadOrSkip(FileVariable, EditionVariable);
        var previous = ReadOrSkip(PreviousFileVariable, PreviousEditionVariable);
        WriteLines(Summary("previous", previous));
        WriteLines(Summary("current", current));

        var statuses = Diff(previous, current, WantedNumbers().Select(static pair => pair.Number));
        WriteLines(statuses.Where(static pair => pair.Status != "same").Select(static pair => $"{pair.Number} {pair.Status}"));
        output.WriteLine($"same {statuses.Count(static pair => pair.Status == "same")}");
        var removed = statuses.Count(static pair => pair.Status == "removed");
        Assert.True(removed == 0, $"{removed} numbers were removed in the current edition: {string.Join(", ", statuses.Where(static pair => pair.Status == "removed").Select(static pair => pair.Number))}");
    }

    /// <summary>Every taxonomy anchor and every declared test rule number, with its source.</summary>
    internal static IReadOnlyList<(string Number, string Source)> WantedNumbers()
    {
        var taxonomy = AnchorCoverageTests.ReadTaxonomy(File.ReadAllText(Path.Combine(RepositoryPaths.Root, AnchorCoverageTests.TaxonomyPath)))
            .SelectMany(static capability => capability.Rules.Select(anchor => (anchor, $"taxonomy {capability.Id}")));
        var tests = RuleIndexTests.TestMethods(typeof(LocalRulesAnchorCheckTests).Assembly)
            .SelectMany(static method => method.GetCustomAttributes(typeof(RuleAttribute), inherit: false)
                .Cast<RuleAttribute>()
                .Select(rule => (rule.Number, $"test {RuleIndexTests.FullName(method)}")));
        return [.. taxonomy.Concat(tests)];
    }

    private static void SkipUnlessSet(string fileVariable)
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(fileVariable)))
        {
            Assert.Skip($"{fileVariable} is not set; see scripts/rules-coverage/README.md, Local Rules Reference");
        }
    }

    private static LocalRulesEdition ReadOrSkip(string fileVariable, string editionVariable)
    {
        SkipUnlessSet(fileVariable);
        var result = Read(RepositoryPaths.Root, Environment.GetEnvironmentVariable(fileVariable)!, Environment.GetEnvironmentVariable(editionVariable), editionVariable);
        Assert.True(result.Failure is null, $"{fileVariable}: {result.Failure}");
        return result.Edition!;
    }

    private void WriteLines(IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            output.WriteLine(line);
        }
    }
}
