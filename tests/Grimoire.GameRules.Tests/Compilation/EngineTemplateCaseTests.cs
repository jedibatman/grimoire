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
    [Rule("702.12b")]
    public void ACompiledIndestructibleCreatureSurvivesLethalDamage() => EngineTemplateCases.ACompiledIndestructibleCreatureSurvivesLethalDamage();

    [Fact]
    [Rule("702.124")]
    public void ACompiledPartnerLineLowersToNoRecords() => EngineTemplateCases.ACompiledPartnerLineLowersToNoRecords();

    [Fact]
    [Rule("305.1")]
    [Rule("305.2")]
    public void ACompiledLandIsPlayedAsTheTurnsLandPlay() => EngineTemplateCases.ACompiledLandIsPlayedAsTheTurnsLandPlay();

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

    /// <summary>
    /// Every case is a rule-indexed test method, and the case methods naming a template together
    /// declare every anchor of that template's capabilities, so a template whose keywords lower
    /// differently can be played by one case per keyword.
    /// </summary>
    [Fact]
    public void TheCaseMethodsOfEachTemplateDeclareEveryAnchorOfItsCapabilities()
    {
        var anchors = Anchors();
        foreach (var testCase in EngineTemplateCases.All)
        {
            var method = typeof(EngineTemplateCaseTests).GetMethod(testCase.Name);
            Assert.NotNull(method);
            Assert.NotNull(method.GetCustomAttribute<FactAttribute>());
        }

        foreach (var rule in OracleGrammar.Starter.Productions.Concat(OracleGrammar.Starter.CharacteristicRules))
        {
            Assert.Empty(MissingAnchors(CaseMethods(rule.Id), [rule.Id], anchors));
        }
    }

    [Fact]
    public void TheAnchorCheckNamesEachAnchorTheCaseMethodsDoNotDeclare()
    {
        var auraMethod = typeof(EngineTemplateCaseTests).GetMethod(nameof(ACompiledAuraEntersAttachedAndModifiesItsCreature))!;
        var combatMethod = typeof(EngineTemplateCaseTests).GetMethod(nameof(CompiledCombatKeywordsGovernAttacksAndBlocks))!;

        Assert.Equal(["603.6a", "121"], MissingAnchors([auraMethod], [OracleGrammar.EnchantCreature, OracleGrammar.SelfEntersDraw], Anchors()));
        Assert.Equal(["702.12"], MissingAnchors([combatMethod], [OracleGrammar.KeywordList], Anchors()));
        Assert.Empty(MissingAnchors(CaseMethods(OracleGrammar.KeywordList), [OracleGrammar.KeywordList], Anchors()));
    }

    private static ImmutableArray<MethodInfo> CaseMethods(string template) =>
    [
        .. EngineTemplateCases.All
            .Where(testCase => testCase.Templates.Contains(template))
            .Select(static testCase => typeof(EngineTemplateCaseTests).GetMethod(testCase.Name)!),
    ];

    /// <summary>The anchors of the templates' capabilities that the methods declare neither directly nor through a rule beneath them.</summary>
    private static IReadOnlyList<string> MissingAnchors(IEnumerable<MethodInfo> methods, IEnumerable<string> templates, Dictionary<string, IReadOnlyList<string>> anchors)
    {
        var covered = methods.SelectMany(static method => method.GetCustomAttributes<RuleAttribute>())
            .SelectMany(static rule => RuleNumbers.SelfAndAncestors(rule.Number))
            .ToHashSet(StringComparer.Ordinal);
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
