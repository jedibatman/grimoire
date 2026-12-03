using System.Collections.Immutable;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Glossary;

namespace Grimoire.GameRules.Tests.Glossary;

/// <summary>The drift check's logic over the synthetic edition and synthetic tables and seed keywords.</summary>
public sealed class GlossaryDriftLogicTests
{
    private static readonly GlossaryEdition Edition = GlossaryEditions.Fixture("rules-edition.txt");

    [Fact]
    public void AnEditionThatMatchesTheTablesHasNoFailure()
    {
        var report = Evaluate(
            [new("Moonwakewalk", "Moonwake")],
            [new("moonwake", OracleKeywordLowering.NotLowerable, []), new("moonwakewalk", OracleKeywordLowering.NotLowerable, [])],
            "Moonwake");

        Assert.Empty(report.Failures);
        Assert.Equal(7, report.Model.Mechanics.Length);
        Assert.Equal(1, report.ResolvedSeedKeywords);
    }

    [Fact]
    public void AKeywordTableEntryTheEditionLacksFailsAndIsNamed()
    {
        var report = Evaluate([], [new("glimmerstride", OracleKeywordLowering.KeywordAbility, []), new("duskwalk", OracleKeywordLowering.NotLowerable, [])]);

        Assert.Equal(["keyword table entry duskwalk resolves to no mechanic"], report.Failures);
    }

    [Fact]
    public void AnAliasTargetThatNamesNoKeywordRuleFails()
    {
        var report = Evaluate([new("Duskwalk", "Dusk")], []);

        Assert.Equal(["alias duskwalk targets no keyword rule"], report.Failures);
    }

    [Fact]
    public void TwoKeywordRulesWithOneNormalizedNameFail()
    {
        var edition = GlossaryEditions.Parse("702. Keyword Abilities\n702.2. Glimmerstride\n702.2a Placeholder text.\n702.3. GLIMMERSTRIDE.\n702.3a Placeholder text.\n");
        var report = GlossaryDrift.Evaluate(edition, KeywordAliases.From([]), [], [], new SeedKeywordSet(0, []));

        Assert.Equal(["duplicate name glimmerstride: rules 702.2, 702.3"], report.Failures);
        Assert.Equal(2, report.KeywordRules.Length);
        Assert.Single(report.Model.Mechanics);
    }

    [Fact]
    public void CandidatesFallIntoTheContainsAndSharesAnEndingGroupsWithoutFailing()
    {
        var report = Evaluate([], [], "Moonwakeful", "Hailcast", "Glimmerstride", "Unrelated");

        Assert.Empty(report.Failures);
        Assert.Equal(["contains Moonwakeful -> moonwake 702.6"], report.Contains.Select(static candidate => candidate.Line(DriftReport.ContainsGroup)));
        Assert.Equal(["shares-an-ending Hailcast -> brindlecast 701.2"], report.SharesAnEnding.Select(static candidate => candidate.Line(DriftReport.SharesAnEndingGroup)));
    }

    [Fact]
    public void AnAliasedSeedKeywordIsNoCandidate()
    {
        var report = Evaluate([new("Moonwakeful", "MOONWAKE")], [], "Moonwakeful");

        Assert.Empty(report.Contains);
        Assert.Equal(1, report.ResolvedSeedKeywords);
    }

    [Fact]
    public void TheReportPrintsNoRuleText()
    {
        var seed = Seed("Moonwakeful", "Hailcast");
        var report = GlossaryDrift.Evaluate(Edition, KeywordAliases.From([new("Duskwalk", "Dusk")]), [new("duskwalk", OracleKeywordLowering.NotLowerable, [])], [], seed);

        var lines = report.Lines(seed).ToArray();
        Assert.NotEmpty(lines);
        Assert.All(lines, static line => Assert.DoesNotContain("Placeholder", line, StringComparison.OrdinalIgnoreCase));
        Assert.All(lines, static line => Assert.DoesNotContain("Example", line, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("hailcast", "brindlecast", true)]
    [InlineData("hailcast", "cast", false)]
    [InlineData("overcast", "brindlecast", true)]
    [InlineData("downpour", "brindlecast", false)]
    [InlineData("ast", "brindlecast", false)]
    public void ASharedEndingIsAtLeastFourCharactersAndShorterThanTheName(string keyword, string name, bool expected) =>
        Assert.Equal(expected, GlossaryDrift.SharesAnEnding(keyword, name));

    private static DriftReport Evaluate(ImmutableArray<KeywordAlias> aliases, ImmutableArray<KeywordEntry> keywords, params string[] seed) =>
        GlossaryDrift.Evaluate(Edition, KeywordAliases.From(aliases), keywords, [], Seed(seed));

    private static SeedKeywordSet Seed(params string[] keywords) => new(keywords.Length, keywords.ToImmutableSortedSet(StringComparer.Ordinal));
}
