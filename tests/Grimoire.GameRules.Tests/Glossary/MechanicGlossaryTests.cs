using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Glossary;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>
/// The glossary read model over synthetic editions, synthetic alias tables, and synthetic keyword
/// tables and productions, through the library's internal overload.
/// </summary>
public sealed class MechanicGlossaryTests
{
    private static readonly GlossaryEdition Edition = GlossaryEditions.Fixture("rules-edition.txt");

    private static readonly ImmutableSortedDictionary<string, KeywordAlias> NoAliases = KeywordAliases.From([]);

    [Fact]
    public void EveryKeywordRuleIsOneMechanicOfItsKindAndTheGeneralRulesAreNot()
    {
        var model = Build(Edition);

        Assert.Equal(GlossaryRulesState.Available, model.RulesState);
        Assert.Same(Edition.Ruleset, model.Ruleset);
        Assert.Equal(
            [
                ("brindlecast", "Brindlecast", MechanicKind.KeywordAction, "701.2"),
                ("scatterhold", "Scatterhold", MechanicKind.KeywordAction, "701.3"),
                ("glimmerstride", "Glimmerstride", MechanicKind.KeywordAbility, "702.2"),
                ("quillback-surge", "Quillback Surge", MechanicKind.KeywordAbility, "702.3"),
                ("ember-tide", "Ember-Tide", MechanicKind.KeywordAbility, "702.4"),
                ("ember-tide-702-5", "Ember Tide", MechanicKind.KeywordAbility, "702.5"),
                ("moonwake", "Moonwake", MechanicKind.KeywordAbility, "702.6"),
            ],
            model.Mechanics.Select(static mechanic => (mechanic.Id, mechanic.Name, mechanic.Kind, mechanic.RuleNumber)));
        Assert.DoesNotContain(model.Mechanics, static mechanic => mechanic.RuleNumber is "701.1" or "702.1");
    }

    [Fact]
    public void AMechanicListsItsKeywordRuleAndSubrulesInSourceOrderWithExamples()
    {
        var glimmerstride = Build(Edition).Find("glimmerstride")!;

        Assert.Equal(["702.2", "702.2a", "702.2b"], glimmerstride.Rules.Select(static rule => rule.Number));
        Assert.Equal([0, 1, 1], glimmerstride.Rules.Select(static rule => rule.Depth));
        Assert.Equal("Glimmerstride", glimmerstride.Rules[0].Text);
        Assert.Empty(glimmerstride.Rules[0].Examples);
        Assert.Equal(
            ["Example: Placeholder first example text for Glimmerstride.", "Example: Placeholder second example text for Glimmerstride."],
            glimmerstride.Rules[1].Examples);
        Assert.Empty(glimmerstride.Rules[2].Examples);
    }

    [Fact]
    public void TheSubtreeKeepsContinuationLinesAndStopsAtASiblingNumber()
    {
        var edition = GlossaryEditions.Parse(
            "702. Keyword Abilities\n" +
            "702.2. Stride\n" +
            "702.2a Placeholder subrule text.\n" +
            "Placeholder continuation text.\n" +
            "Example: Placeholder example text.\n" +
            "702.2b Placeholder second subrule text.\n" +
            "702.20. Longstride.\n" +
            "702.20a Placeholder subrule text.\n");

        var model = Build(edition);
        var stride = model.Find("stride")!;

        Assert.Equal(["702.2", "702.2a", "702.2b"], stride.Rules.Select(static rule => rule.Number));
        Assert.Equal("Placeholder subrule text.\nPlaceholder continuation text.", stride.Rules[1].Text);
        Assert.Equal(["Example: Placeholder example text."], stride.Rules[1].Examples);
        Assert.Equal("Longstride", model.Find("longstride")!.Name);
        Assert.Equal(["702.20", "702.20a"], model.Find("longstride")!.Rules.Select(static rule => rule.Number));
    }

    [Fact]
    public void TheEditionIsReadInOrderPositionOrderWhateverTheRowOrder()
    {
        var shuffled = Edition with { Rules = [.. Edition.Rules.Reverse()] };

        Assert.Equal(Render(Build(Edition)), Render(Build(shuffled)));
    }

    [Fact]
    public void AMechanicKeepsItsIdentifierWhenItIsRenumbered()
    {
        var before = Build(Edition).Find("moonwake")!;
        var after = Build(GlossaryEditions.Fixture("rules-edition-renumbered.txt")).Find("moonwake")!;

        Assert.Equal("702.6", before.RuleNumber);
        Assert.Equal("702.7", after.RuleNumber);
        Assert.Equal(["702.7", "702.7a", "702.7b"], after.Rules.Select(static rule => rule.Number));
    }

    [Fact]
    public void OnlyTheFirstOfTwoKeywordRulesWithOneNormalizedNameIsAMechanic()
    {
        var model = Build(GlossaryEditions.Parse(
            "702. Keyword Abilities\n702.2. Glimmerstride\n702.2a Placeholder text.\n702.3. GLIMMERSTRIDE.\n702.3a Placeholder text.\n702.4. Moonwake\n"));

        Assert.Equal(["glimmerstride", "moonwake"], model.Mechanics.Select(static mechanic => mechanic.Id));
        Assert.Equal("702.2", model.Find("glimmerstride")!.RuleNumber);
    }

    [Theory]
    [InlineData("Glimmerstride", "glimmerstride")]
    [InlineData("Quillback Surge", "quillback-surge")]
    [InlineData("For Glory!", "for-glory")]
    [InlineData("∞ (Boundless)", "boundless")]
    [InlineData("Jump--Start 2", "jump-start-2")]
    public void TheIdentifierIsAnAsciiSlugOfTheNormalizedName(string name, string id) =>
        Assert.Equal(id, MechanicGlossary.Identifier(name.ToLowerInvariant()));

    [Fact]
    public void CatalogKeywordsAreTheNameAndItsAliasFormsUnderKeywordEquality()
    {
        var aliases = KeywordAliases.From([new("Moonwakewalk", "MOONWAKE"), new("Duskmoonwake", "moonwake"), new("Hailcast", "Brindlecast")]);

        var model = Build(Edition, aliases: aliases);

        Assert.Equal(["Moonwake", "Duskmoonwake", "Moonwakewalk"], model.Find("moonwake")!.CatalogKeywords);
        Assert.Equal(["Brindlecast", "Hailcast"], model.Find("brindlecast")!.CatalogKeywords);
        Assert.Equal(["Scatterhold"], model.Find("scatterhold")!.CatalogKeywords);
    }

    [Fact]
    public void CapabilitiesComeFromTheKeywordTableAndTheTaxonomyAnchorsInTaxonomyOrder()
    {
        ImmutableArray<GlossaryCapability> taxonomy =
        [
            new("cap.anchored", false, ["702.2b"]),
            new("cap.second", false, []),
            new("cap.first", true, []),
            new("cap.elsewhere", true, ["100.1"]),
        ];

        var glimmerstride = Build(Edition, taxonomy, keywords: [new("glimmerstride", OracleKeywordLowering.NotLowerable, ["cap.first", "cap.second"])]).Find("glimmerstride")!;

        Assert.Equal(
            [new MechanicCapability("cap.anchored", false), new MechanicCapability("cap.second", false), new MechanicCapability("cap.first", true)],
            glimmerstride.Capabilities);
        Assert.Equal(MechanicEngineStatus.Partial, glimmerstride.EngineStatus);
    }

    [Fact]
    public void ACapabilityTheTaxonomyLacksIsNotPresentAndSortsLast()
    {
        var glimmerstride = Build(
            Edition,
            [new("cap.listed", true, [])],
            keywords: [new("glimmerstride", OracleKeywordLowering.KeywordAbility, ["cap.unlisted-b", "cap.listed", "cap.unlisted-a"])]).Find("glimmerstride")!;

        Assert.Equal(["cap.listed", "cap.unlisted-a", "cap.unlisted-b"], glimmerstride.Capabilities.Select(static capability => capability.Id));
        Assert.Equal([true, false, false], glimmerstride.Capabilities.Select(static capability => capability.Present));
    }

    [Fact]
    public void ParserRecognitionComesFromTheGrammar()
    {
        ImmutableArray<GlossaryCapability> taxonomy = [new("cap.produced", true, []), new("cap.waiting", false, [])];
        var model = Build(
            Edition,
            taxonomy,
            keywords:
            [
                new("scatterhold", OracleKeywordLowering.NotLowerable, ["cap.waiting"]),
                new("glimmerstride", OracleKeywordLowering.NoRecords, []),
            ],
            productions: [Production("keyword.brindlecast", ["cap.produced"], "Brindlecast")]);

        var brindlecast = model.Find("brindlecast")!;
        Assert.Equal(MechanicParserRecognition.Lowerable, brindlecast.ParserRecognition);
        Assert.Equal([new MechanicCapability("cap.produced", true)], brindlecast.Capabilities);
        Assert.Equal(MechanicEngineStatus.Implemented, brindlecast.EngineStatus);

        Assert.Equal(MechanicParserRecognition.Recognized, model.Find("scatterhold")!.ParserRecognition);
        Assert.Equal(MechanicEngineStatus.NotImplemented, model.Find("scatterhold")!.EngineStatus);

        var glimmerstride = model.Find("glimmerstride")!;
        Assert.Equal(MechanicParserRecognition.Lowerable, glimmerstride.ParserRecognition);
        Assert.Empty(glimmerstride.Capabilities);
        Assert.Equal(MechanicEngineStatus.NoCapabilityNeeded, glimmerstride.EngineStatus);

        var moonwake = model.Find("moonwake")!;
        Assert.Equal(MechanicParserRecognition.CatalogOnly, moonwake.ParserRecognition);
        Assert.Empty(moonwake.Capabilities);
        Assert.Equal(MechanicEngineStatus.NotImplemented, moonwake.EngineStatus);
    }

    [Fact]
    public void AProductionMakesAKeywordLowerableEvenBesideANotLowerableTableEntry()
    {
        var scatterhold = Build(
            Edition,
            [new("cap.waiting", false, []), new("cap.produced", true, [])],
            keywords: [new("scatterhold", OracleKeywordLowering.NotLowerable, ["cap.waiting"])],
            productions: [Production("keyword.scatterhold", ["cap.produced"], "Scatterhold")]).Find("scatterhold")!;

        Assert.Equal(MechanicParserRecognition.Lowerable, scatterhold.ParserRecognition);
        Assert.Equal(["cap.waiting", "cap.produced"], scatterhold.Capabilities.Select(static capability => capability.Id));
        Assert.Equal(MechanicEngineStatus.Partial, scatterhold.EngineStatus);
    }

    [Fact]
    public void KeywordCasingThatDiffersAcrossSourcesStillMatches()
    {
        var model = Build(
            Edition,
            [new("cap.surge", true, []), new("cap.tide", true, []), new("cap.produced", true, [])],
            KeywordAliases.From([new("Quillback SURGEwalk", "QUILLBACK SURGE")]),
            [new("quillback surge", OracleKeywordLowering.KeywordAbility, ["cap.surge"]), new("QUILLBACK surgewalk", OracleKeywordLowering.NotLowerable, ["cap.tide"])],
            [Production("keyword.quillback", ["cap.produced"], "Quillback surge")]);

        var quillback = model.Find("quillback-surge")!;
        Assert.Equal(["Quillback Surge", "Quillback SURGEwalk"], quillback.CatalogKeywords);
        Assert.Equal(["cap.surge", "cap.tide", "cap.produced"], quillback.Capabilities.Select(static capability => capability.Id));
        Assert.Equal(MechanicParserRecognition.Lowerable, quillback.ParserRecognition);
        Assert.Equal(MechanicEngineStatus.Implemented, quillback.EngineStatus);
    }

    [Fact]
    public void EveryEngineStatusFollowsItsCapabilitiesAndRecognition()
    {
        ImmutableArray<GlossaryCapability> taxonomy = [new("cap.on", true, []), new("cap.off", false, [])];
        var model = Build(
            Edition,
            taxonomy,
            keywords:
            [
                new("brindlecast", OracleKeywordLowering.NotLowerable, ["cap.on"]),
                new("scatterhold", OracleKeywordLowering.NotLowerable, ["cap.on", "cap.off"]),
                new("glimmerstride", OracleKeywordLowering.IndestructibleEffect, []),
                new("moonwake", OracleKeywordLowering.NotLowerable, ["cap.off"]),
                new("ember tide", OracleKeywordLowering.NotLowerable, []),
            ]);

        Assert.Equal(
            [
                ("brindlecast", MechanicEngineStatus.Implemented),
                ("scatterhold", MechanicEngineStatus.Partial),
                ("glimmerstride", MechanicEngineStatus.NoCapabilityNeeded),
                ("quillback-surge", MechanicEngineStatus.NotImplemented),
                ("ember-tide", MechanicEngineStatus.NotImplemented),
                ("ember-tide-702-5", MechanicEngineStatus.NotImplemented),
                ("moonwake", MechanicEngineStatus.NotImplemented),
            ],
            model.Mechanics.Select(static mechanic => (mechanic.Id, mechanic.EngineStatus)));
        Assert.Equal(MechanicParserRecognition.Recognized, model.Find("ember-tide-702-5")!.ParserRecognition);
    }

    [Fact]
    public void TheCommittedTablesBuildTheSyntheticEdition()
    {
        var model = MechanicGlossary.Build(Edition, []);

        Assert.Equal(7, model.Mechanics.Length);
        Assert.All(model.Mechanics, static mechanic => Assert.Equal(MechanicParserRecognition.CatalogOnly, mechanic.ParserRecognition));
        Assert.All(model.Mechanics, static mechanic => Assert.Equal(MechanicEngineStatus.NotImplemented, mechanic.EngineStatus));
    }

    [Theory]
    [InlineData(GlossaryRulesState.NoText)]
    [InlineData(GlossaryRulesState.NoRuleset)]
    [InlineData(GlossaryRulesState.Unavailable)]
    public void EveryOtherRulesStateIsAnEmptyGlossaryThatNamesIt(GlossaryRulesState state)
    {
        var ruleset = state == GlossaryRulesState.NoText ? Edition.Ruleset : null;
        var model = MechanicGlossary.Empty(state, ruleset);

        Assert.Equal(state, model.RulesState);
        Assert.Same(ruleset, model.Ruleset);
        Assert.Empty(model.Mechanics);
        Assert.Empty(MechanicGlossary.Search(model, null, null, null));
        Assert.Null(model.Find("moonwake"));
    }

    [Fact]
    public void AnAvailableGlossaryIsOnlyBuiltFromAnEdition() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => MechanicGlossary.Empty(GlossaryRulesState.Available, null));

    [Fact]
    public void AnEditionWithoutKeywordRulesIsAvailableAndEmpty()
    {
        var model = Build(GlossaryEditions.Parse("100. General\n100.1. Placeholder text.\n"));

        Assert.Equal(GlossaryRulesState.Available, model.RulesState);
        Assert.Empty(model.Mechanics);
    }

    [Fact]
    public void WithoutAQueryEveryMechanicIsOrderedByLoweredName()
    {
        var matches = MechanicGlossary.Search(Build(Edition), "  ", null, null);

        Assert.Equal(
            ["brindlecast", "ember tide", "ember-tide", "glimmerstride", "moonwake", "quillback surge", "scatterhold"],
            matches.Select(static match => match.Mechanic.Name.ToLowerInvariant()));
        Assert.All(matches, static match => Assert.Null(match.Match));
    }

    [Fact]
    public void KindAndStatusFilterTheResults()
    {
        var model = Build(Edition, [new("cap.on", true, [])], keywords: [new("moonwake", OracleKeywordLowering.KeywordAbility, ["cap.on"])]);

        Assert.Equal(["brindlecast", "scatterhold"], MechanicGlossary.Search(model, null, MechanicKind.KeywordAction, null).Select(static match => match.Mechanic.Id));
        Assert.Equal(["moonwake"], MechanicGlossary.Search(model, null, null, MechanicEngineStatus.Implemented).Select(static match => match.Mechanic.Id));
        Assert.Empty(MechanicGlossary.Search(model, "moon", MechanicKind.KeywordAction, null));
    }

    [Fact]
    public void MatchesAreOrderedByKindThenExactThenPrefixThenLoweredName()
    {
        var edition = GlossaryEditions.Parse(
            "702. Keyword Abilities\n" +
            "702.2. Longstride\n" +
            "702.3. Glow\n" +
            "702.3a Placeholder text that mentions a stride.\n" +
            "702.4. Stride Ahead\n" +
            "702.5. Blink\n" +
            "702.6. Stride\n" +
            "702.7. Astride\n" +
            "702.8. Hush\n" +
            "702.8a Placeholder text.\n");
        var model = Build(edition, aliases: KeywordAliases.From([new("Blinkstride", "Blink")]));

        var matches = MechanicGlossary.Search(model, " STRIDE ", null, null);

        Assert.Equal(
            [
                ("stride", MechanicMatchKind.Name),
                ("stride-ahead", MechanicMatchKind.Name),
                ("astride", MechanicMatchKind.Name),
                ("longstride", MechanicMatchKind.Name),
                ("blink", MechanicMatchKind.Keyword),
                ("glow", MechanicMatchKind.RuleText),
            ],
            matches.Select(static match => (match.Mechanic.Id, match.Match!.Value)));
    }

    [Theory]
    [InlineData("702.2a", new[] { "glimmerstride" })]
    [InlineData("702.2", new[] { "glimmerstride" })]
    [InlineData("702.2.", new[] { "glimmerstride" })]
    [InlineData("701.2A", new[] { "brindlecast" })]
    [InlineData("701", new[] { "brindlecast", "scatterhold" })]
    [InlineData("7", new[] { "brindlecast", "ember tide", "ember-tide", "glimmerstride", "moonwake", "quillback surge", "scatterhold" })]
    [InlineData("702.20", new string[0])]
    [InlineData("100.1", new string[0])]
    public void ARuleNumberMatchesItsMechanicsByRuleNumber(string query, string[] names)
    {
        var matches = MechanicGlossary.Search(Build(Edition), query, null, null);

        Assert.Equal(names, matches.Select(static match => match.Mechanic.Name.ToLowerInvariant()));
        Assert.All(matches, static match => Assert.Equal(MechanicMatchKind.RuleNumber, match.Match));
    }

    [Fact]
    public void MatchesRankNameThenKeywordThenRuleNumberThenRuleText()
    {
        var edition = GlossaryEditions.Parse(
            "702. Keyword Abilities\n" +
            "702.2. Glow\n" +
            "702.2a Placeholder text that cites rule 702.3.\n" +
            "702.3. Hush\n" +
            "702.3a Placeholder text.\n" +
            "702.4. Blink\n" +
            "702.4a Placeholder text.\n" +
            "702.5. Echo 702.3\n" +
            "702.5a Placeholder text.\n");
        var model = Build(edition, aliases: KeywordAliases.From([new("Blink 702.3", "Blink")]));

        var matches = MechanicGlossary.Search(model, "702.3", null, null);

        Assert.Equal(
            [
                ("echo-702-3", MechanicMatchKind.Name),
                ("blink", MechanicMatchKind.Keyword),
                ("hush", MechanicMatchKind.RuleNumber),
                ("glow", MechanicMatchKind.RuleText),
            ],
            matches.Select(static match => (match.Mechanic.Id, match.Match!.Value)));
    }

    [Fact]
    public void AWordOnlyInOneMechanicsRuleTextMatchesByRuleText()
    {
        var matches = MechanicGlossary.Search(Build(Edition), "Second", null, null);

        Assert.Equal([("glimmerstride", MechanicMatchKind.RuleText)], matches.Select(static match => (match.Mechanic.Id, match.Match!.Value)));
        Assert.Equal(["moonwake"], MechanicGlossary.Search(Build(Edition), "last subrule", null, null).Select(static match => match.Mechanic.Id));
    }

    [Fact]
    public void AQueryIsAtMostOneHundredCodePointsAfterTrimming()
    {
        var astral = string.Concat(Enumerable.Repeat("\U0001F31F", 100));

        Assert.True(MechanicGlossary.IsQueryValid(null));
        Assert.True(MechanicGlossary.IsQueryValid("  " + new string('a', 100) + "  "));
        Assert.True(MechanicGlossary.IsQueryValid(astral));
        Assert.False(MechanicGlossary.IsQueryValid(new string('a', 101)));
        Assert.False(MechanicGlossary.IsQueryValid(astral + "a"));
        Assert.Throws<ArgumentException>(() => MechanicGlossary.Search(Build(Edition), new string('a', 101), null, null));
    }

    [Fact]
    public void BuildAndSearchAreDeterministic()
    {
        var aliases = KeywordAliases.From([new("Moonwakewalk", "Moonwake")]);
        ImmutableArray<GlossaryCapability> taxonomy = [new("cap.a", true, ["702.6a"]), new("cap.b", false, [])];
        ImmutableArray<KeywordEntry> keywords = [new("glimmerstride", OracleKeywordLowering.KeywordAbility, ["cap.b", "cap.a"])];

        var first = Build(Edition, taxonomy, aliases, keywords);
        var second = Build(GlossaryEditions.Fixture("rules-edition.txt"), taxonomy, aliases, keywords);

        Assert.Equal(Render(first), Render(second));
        Assert.Equal(
            MechanicGlossary.Search(first, "e", null, null).Select(static match => (match.Mechanic.Id, match.Match)),
            MechanicGlossary.Search(second, "e", null, null).Select(static match => (match.Mechanic.Id, match.Match)));
    }

    [Fact]
    public void RulesPrintNoRuleTextOrExamples()
    {
        const string text = "Placeholder body text.";
        const string example = "Example: Placeholder example text.";

        var editionRule = new GlossaryEditionRule("702.2a", 7, text, [example]).ToString();
        var mechanicRule = new MechanicRule("702.2a", 1, text, [example]).ToString();

        Assert.Equal("GlossaryEditionRule { Number = 702.2a, OrderIndex = 7, ExampleCount = 1 }", editionRule);
        Assert.Equal("MechanicRule { Number = 702.2a, Depth = 1, ExampleCount = 1 }", mechanicRule);
        Assert.DoesNotContain(text, editionRule + mechanicRule, StringComparison.Ordinal);
        Assert.DoesNotContain(example, editionRule + mechanicRule, StringComparison.Ordinal);
    }

    private static MechanicGlossaryModel Build(
        GlossaryEdition edition,
        ImmutableArray<GlossaryCapability> capabilities = default,
        ImmutableSortedDictionary<string, KeywordAlias>? aliases = null,
        ImmutableArray<KeywordEntry> keywords = default,
        ImmutableArray<GrammarRule> productions = default) =>
        MechanicGlossary.Build(
            edition,
            capabilities.IsDefault ? [] : capabilities,
            aliases ?? NoAliases,
            keywords.IsDefault ? [] : keywords,
            productions.IsDefault ? [] : productions);

    private static GrammarRule Production(string id, ImmutableArray<string> capabilities, params string[] keywordFacts) =>
        new(id, true, OracleNodeKind.Keyword, [], OracleLoweringKind.Cycling, capabilities) { KeywordFacts = [.. keywordFacts] };

    /// <summary>Every field of every mechanic, as lines, so two models compare by value.</summary>
    private static string Render(MechanicGlossaryModel model) => string.Join(
        "\n",
        model.Mechanics.Select(static mechanic => string.Join(
            " | ",
            mechanic.Id,
            mechanic.Name,
            GlossaryNames.NameOf(mechanic.Kind),
            mechanic.RuleNumber,
            string.Join(",", mechanic.CatalogKeywords),
            string.Join(",", mechanic.Rules.Select(static rule => $"{rule.Number}@{rule.Depth}:{rule.Text}:{string.Join(";", rule.Examples)}")),
            string.Join(",", mechanic.Capabilities.Select(static capability => $"{capability.Id}={capability.Present}")),
            GlossaryNames.NameOf(mechanic.ParserRecognition),
            GlossaryNames.NameOf(mechanic.EngineStatus))));
}
