using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Architecture;
using Grimoire.GameRules.Tests.Compilation.Goldens;
using Grimoire.GameRules.Tests.RuleIndex;
using Grimoire.GameRules.Tests.Support;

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
    [Rule("704.5j")]
    public void ACompiledLegendaryPermanentKeepsOneOfTwoCopies() => EngineTemplateCases.ACompiledLegendaryPermanentKeepsOneOfTwoCopies();

    [Fact]
    [Rule("605.1a")]
    [Rule("605.3b")]
    [Rule("106.4")]
    [Rule("602.5")]
    public void CompiledManaAbilitiesAddTheirManaWithoutTheStack() => EngineTemplateCases.CompiledManaAbilitiesAddTheirManaWithoutTheStack();

    [Fact]
    [Rule("305.6")]
    [Rule("605.3b")]
    [Rule("106.4")]
    public void ACompiledTypedLandTapsForEachOfItsTypes() => EngineTemplateCases.ACompiledTypedLandTapsForEachOfItsTypes();

    [Fact]
    [Rule("602.2")]
    [Rule("121.1")]
    [Rule("701.22a")]
    [Rule("702.29a")]
    public void CompiledActivatedAbilitiesResolveFromTheStack() => EngineTemplateCases.CompiledActivatedAbilitiesResolveFromTheStack();

    [Fact]
    [Rule("602.2")]
    [Rule("701.23a")]
    [Rule("401.1")]
    public void CompiledLibrarySearchesPutALandOntoTheBattlefield() => EngineTemplateCases.CompiledLibrarySearchesPutALandOntoTheBattlefield();

    [Fact]
    [Rule("603.6a")]
    [Rule("701.22a")]
    public void CompiledEnterTriggersScryAndExileAGraveyard() => EngineTemplateCases.CompiledEnterTriggersScryAndExileAGraveyard();

    [Fact]
    [Rule("305.1")]
    [Rule("614.1c")]
    public void CompiledLandsEnterTappedUnlessTheirConditionHolds() => EngineTemplateCases.CompiledLandsEnterTappedUnlessTheirConditionHolds();

    [Fact]
    [Rule("601.2f")]
    public void CompiledCostReductionsLowerArtifactAndAuraSpells() => EngineTemplateCases.CompiledCostReductionsLowerArtifactAndAuraSpells();

    [Fact]
    [Rule("502.3")]
    public void ACompiledStaticUntapUntapsArtifactsDuringAnotherPlayersUntapStep() => EngineTemplateCases.ACompiledStaticUntapUntapsArtifactsDuringAnotherPlayersUntapStep();

    [Fact]
    [Rule("601.2a")]
    [Rule("202.1a")]
    [Rule("304.1")]
    [Rule("307.1")]
    [Rule("608.2n")]
    public void ACompiledInstantAndSorceryResolveIntoTheGraveyard() => EngineTemplateCases.ACompiledInstantAndSorceryResolveIntoTheGraveyard();

    [Fact]
    [Rule("701.8a")]
    [Rule("701.13a")]
    [Rule("601.2c")]
    public void CompiledTargetedRemovalDestroysOrExilesItsTarget() => EngineTemplateCases.CompiledTargetedRemovalDestroysOrExilesItsTarget();

    [Fact]
    [Rule("701.6a")]
    public void ACompiledCounterspellCountersAnotherSeatsSpell() => EngineTemplateCases.ACompiledCounterspellCountersAnotherSeatsSpell();

    [Fact]
    [Rule("120.3a")]
    [Rule("704.5g")]
    public void ACompiledBurnSpellDealsDamageToAPlayerOrACreature() => EngineTemplateCases.ACompiledBurnSpellDealsDamageToAPlayerOrACreature();

    [Fact]
    [Rule("121.1")]
    public void CompiledDrawSpellsDrawForTheirPlayers() => EngineTemplateCases.CompiledDrawSpellsDrawForTheirPlayers();

    [Fact]
    [Rule("701.8a")]
    [Rule("120.3a")]
    public void CompiledSweepersDestroyOrDamageEveryCreature() => EngineTemplateCases.CompiledSweepersDestroyOrDamageEveryCreature();

    [Fact]
    [Rule("701.23a")]
    [Rule("401.1")]
    public void ACompiledForestSearchPutsAForestOntoTheBattlefield() => EngineTemplateCases.ACompiledForestSearchPutsAForestOntoTheBattlefield();

    /// <summary>The metadata-only record's case declares the record's own rule instead of its awaited capability's anchors (design Decision 6).</summary>
    [Fact]
    [Rule("402.2")]
    public void ACompiledNoMaximumHandSizeRecordChangesNoBehavior() => EngineTemplateCases.ACompiledNoMaximumHandSizeRecordChangesNoBehavior();

    /// <summary>
    /// The tripwire of design Decision 6: the engine has no cleanup-step discard (rule 514.1), so a
    /// player with more than seven cards keeps them all from the end step into the next turn. A
    /// change that adds the discard fails this test and must make the no-maximum-hand-size record
    /// behavioral, remove it from the metadata-only list, and replace this test.
    /// </summary>
    [Fact]
    [Rule("402.2")]
    public void APlayerKeepsEveryCardFromTheEndStepIntoTheNextTurn()
    {
        var bundle = TestCards.Bundle([TestCards.CreatureCapability("tripwire-vanilla", "Tripwire Vanilla", "{1}", 1, 1)]);
        var game = Engine.Turn.TurnTestGames.AtStep(
            TestGames.CompleteSetup(TestGames.New("tripwire:hand-size", [new Seat { PlayerId = "p1" }, new Seat { PlayerId = "p2" }, new Seat { PlayerId = "p3" }, new Seat { PlayerId = "p4" }], bundle)),
            TurnPhase.Ending,
            TurnStep.EndStep);
        game = Engine.Mana.ManaTestGames.Place(game, bundle, "p1", Zone.Hand, Enumerable.Repeat(TestCards.Card("tripwire-vanilla"), 9));

        for (var step = 0; game.ActivePlayerId == "p1"; step++)
        {
            Assert.True(step < 16, "the turn did not end");
            game = TestGames.ApplyAll(game, TestGames.Action("pass_priority", game.PriorityPlayerId!, "pass_priority"));
        }

        Assert.Equal(9, game.Players["p1"].Zones.Hand.Length);
    }

    /// <summary>
    /// The anchor exemption is read from the published metadata-only list and the goldens: it applies
    /// to a production whose accepted goldens lower only to metadata-only records, which is the
    /// hand-size production alone, and never to one that lowers to such a record and any other.
    /// </summary>
    [Fact]
    public void TheMetadataOnlyAnchorExemptionAppliesToTheHandSizeProductionAlone()
    {
        Assert.Equal(
            [OracleGrammar.NoMaximumHandSize],
            OracleGrammar.Starter.Productions.Where(static rule => MetadataOnlyRule(rule.Id) is not null).Select(static rule => rule.Id));
        Assert.Equal("402.2", MetadataOnlyRule(OracleGrammar.NoMaximumHandSize));

        var record = new System.Text.Json.Nodes.JsonObject { ["type"] = MetadataOnlyRecords.NoMaximumHandSize };
        var other = new System.Text.Json.Nodes.JsonObject { ["type"] = "enters_tapped" };
        Assert.Equal("402.2", MetadataOnlyRule([Golden([], [record.DeepClone()])]));
        Assert.Null(MetadataOnlyRule([Golden([], [record.DeepClone(), other.DeepClone()])]));
        Assert.Null(MetadataOnlyRule([Golden([other.DeepClone()], [record.DeepClone()])]));
        Assert.Null(MetadataOnlyRule([Golden([], [record.DeepClone()]), Golden([], [other.DeepClone()])]));
        Assert.Null(MetadataOnlyRule([]));
    }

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
            if (MetadataOnlyRule(rule.Id) is { } own)
            {
                // A production lowering only to metadata-only records declares the record's own rule (design Decision 6).
                Assert.NotEmpty(CaseMethods(rule.Id));
                Assert.All(CaseMethods(rule.Id), method => Assert.Equal([own], method.GetCustomAttributes<RuleAttribute>().Select(static tag => tag.Number)));
                continue;
            }

            Assert.Empty(MissingAnchors(CaseMethods(rule.Id), [rule.Id], anchors));
        }
    }

    /// <summary>
    /// The rule a metadata-only record's case declares, when every accepted golden of the production
    /// lowers to records on the published metadata-only list and nothing else; null otherwise.
    /// </summary>
    private static string? MetadataOnlyRule(string ruleId)
    {
        var path = Path.Combine(OracleGoldenTests.GoldensDirectory, ruleId + ".json");
        return OracleGrammar.Starter.Rule(ruleId) is { IsProduction: true } && File.Exists(path)
            ? MetadataOnlyRule([.. System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!["cases"]!.AsArray().Select(static golden => golden!["expected"])])
            : null;
    }

    private static string? MetadataOnlyRule(ImmutableArray<System.Text.Json.Nodes.JsonNode?> expected)
    {
        var nodes = expected.OfType<System.Text.Json.Nodes.JsonObject>().Select(static result => result["node"]).OfType<System.Text.Json.Nodes.JsonObject>().ToImmutableArray();
        var types = nodes.SelectMany(static node => node["effects"]!.AsArray().Select(static effect => (string?)effect!["type"])).ToImmutableArray();
        return !nodes.IsEmpty && nodes.All(static node => node["abilities"]!.AsArray().Count == 0) && !types.IsEmpty && types.All(static type => type is not null && MetadataOnlyRecords.All.Contains(type))
            ? types.Distinct(StringComparer.Ordinal).Select(static type => MetadataOnlyRules[type!]).Single()
            : null;
    }

    /// <summary>The rule each metadata-only record kind declares in place of its awaited capability's anchors.</summary>
    private static ImmutableSortedDictionary<string, string> MetadataOnlyRules { get; } =
        global::Grimoire.GameRules.Canonical.SortedKeyed.From([KeyValuePair.Create(MetadataOnlyRecords.NoMaximumHandSize, "402.2")]);

    private static System.Text.Json.Nodes.JsonObject Golden(System.Text.Json.Nodes.JsonArray abilities, System.Text.Json.Nodes.JsonArray effects) =>
        new() { ["node"] = new System.Text.Json.Nodes.JsonObject { ["abilities"] = abilities, ["effects"] = effects } };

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
