using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Tests.Architecture;
using Grimoire.GameRules.Tests.Compilation.Goldens;
using Grimoire.GameRules.Tests.RuleIndex;

namespace Grimoire.GameRules.Tests.Compilation;

/// <summary>
/// Runs each engine template case as a test that declares the rule anchors of its templates'
/// capabilities, and checks that every production and characteristic rule has goldens and a case.
/// </summary>
public sealed class EngineTemplateCaseTests
{
    [Fact]
    [Rule("702.3b")]
    [Rule("702.9b")]
    [Rule("702.17b")]
    [Rule("702.20b")]
    public void CompiledCombatKeywordsGovernAttacksAndBlocks() => EngineTemplateCases.CompiledCombatKeywordsGovernAttacksAndBlocks();

    [Fact]
    [Rule("303.4a")]
    public void ACompiledAuraEntersAttachedAndModifiesItsCreature() => EngineTemplateCases.ACompiledAuraEntersAttachedAndModifiesItsCreature();

    [Fact]
    [Rule("603.6a")]
    [Rule("121.1")]
    public void ACompiledEnterTriggerDrawsWhenThePermanentEnters() => EngineTemplateCases.ACompiledEnterTriggerDrawsWhenThePermanentEnters();

    [Fact]
    [Rule("601.2h")]
    [Rule("202.1a")]
    public void CompiledCreatureStatsHoldOnTheBattlefield() => EngineTemplateCases.CompiledCreatureStatsHoldOnTheBattlefield();

    [Fact]
    [Rule("605.3b")]
    [Rule("106.4")]
    public void ACompiledBasicLandTapsForItsColor() => EngineTemplateCases.ACompiledBasicLandTapsForItsColor();

    [Fact]
    [Rule("601.2h")]
    [Rule("202.1a")]
    public void ACompiledTextlessPermanentResolvesOntoTheBattlefield() => EngineTemplateCases.ACompiledTextlessPermanentResolvesOntoTheBattlefield();

    [Fact]
    public void EveryProductionAndRuleHasAGoldensFileAndAnEngineCase()
    {
        foreach (var rule in OracleGrammar.Starter.Productions.Concat(OracleGrammar.Starter.CharacteristicRules))
        {
            Assert.True(File.Exists(Path.Combine(OracleGoldenTests.GoldensDirectory, rule.Id + ".json")), rule.Id);
            Assert.Contains(EngineTemplateCases.All, testCase => testCase.Templates.Contains(rule.Id));
        }

        Assert.All(EngineTemplateCases.All, static testCase => Assert.All(testCase.Templates, static template => Assert.NotNull(OracleGrammar.Starter.Rule(template))));
    }

    [Fact]
    public void EachCaseMethodDeclaresEveryAnchorOfItsTemplatesCapabilities()
    {
        var anchors = Anchors();
        foreach (var testCase in EngineTemplateCases.All)
        {
            var method = typeof(EngineTemplateCaseTests).GetMethod(testCase.Name);
            Assert.NotNull(method);
            Assert.NotNull(method.GetCustomAttribute<FactAttribute>());
            Assert.Empty(MissingAnchors(method, testCase.Templates, anchors));
        }
    }

    [Fact]
    public void TheAnchorCheckNamesEachAnchorACaseMethodDoesNotDeclare()
    {
        var auraMethod = typeof(EngineTemplateCaseTests).GetMethod(nameof(ACompiledAuraEntersAttachedAndModifiesItsCreature))!;

        Assert.Equal(["603.6a", "121"], MissingAnchors(auraMethod, [OracleGrammar.EnchantCreature, OracleGrammar.SelfEntersDraw], Anchors()));
    }

    /// <summary>The anchors of the templates' capabilities that the method declares neither directly nor through a rule beneath them.</summary>
    private static IReadOnlyList<string> MissingAnchors(MethodInfo method, IEnumerable<string> templates, Dictionary<string, IReadOnlyList<string>> anchors)
    {
        var covered = method.GetCustomAttributes<RuleAttribute>().SelectMany(static rule => RuleNumbers.SelfAndAncestors(rule.Number)).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. templates.SelectMany(static template => OracleGrammar.Starter.Rule(template)!.Capabilities)
                .Distinct(StringComparer.Ordinal)
                .SelectMany(capability => anchors[capability])
                .Where(anchor => !covered.Contains(anchor)),
        ];
    }

    private static Dictionary<string, IReadOnlyList<string>> Anchors() =>
        AnchorCoverageTests.ReadTaxonomy(File.ReadAllText(Path.Combine(RepositoryPaths.Root, AnchorCoverageTests.TaxonomyPath)))
            .ToDictionary(static capability => capability.Id, static capability => capability.Rules, StringComparer.Ordinal);

    [Fact]
    public void EveryTemplateIsTestedWhenEveryCaseAndGoldenPasses()
    {
        Assert.Empty(EngineTemplateCases.UntestedTemplates(OracleGrammar.Starter, static _ => true));
        Assert.Equal([OracleGrammar.BasicLandMana], EngineTemplateCases.UntestedTemplates(OracleGrammar.Starter, static id => id != OracleGrammar.BasicLandMana));

        var extra = new GrammarRule("characteristic.untested", false, OracleNodeKind.Characteristic, [], OracleLoweringKind.PermanentCard, [OracleGrammar.BasicCastingAndCosts]);
        var grammar = OracleGrammar.Starter with { CharacteristicRules = OracleGrammar.Starter.CharacteristicRules.Add(extra) };
        Assert.Equal(["characteristic.untested"], EngineTemplateCases.UntestedTemplates(grammar, static _ => true));
    }

    [Fact]
    public void AFailingCaseLeavesItsTemplatesUntested()
    {
        ImmutableArray<EngineTemplateCase> cases =
        [
            .. EngineTemplateCases.All,
            new("FailingAssertion", [OracleGrammar.KeywordList], static () => Assert.Fail("probe")),
            new("FailingException", [OracleGrammar.PermanentCard], static () => throw new FormatException("probe")),
        ];

        Assert.Equal([OracleGrammar.PermanentCard, OracleGrammar.KeywordList], EngineTemplateCases.UntestedTemplates(OracleGrammar.Starter, static _ => true, cases));
    }
}
