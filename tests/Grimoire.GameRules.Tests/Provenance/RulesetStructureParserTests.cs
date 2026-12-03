using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Provenance;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Provenance;

/// <summary>
/// Rule numbering, hierarchy, headings, line digests, text, and examples from synthetic rules
/// text and the synthetic editions under <c>tests/Fixtures/glossary/</c>.
/// </summary>
public sealed class RulesetStructureParserTests
{
    private const string Fixture =
        "100. General\n" +
        "100.1. These synthetic rules exist only for tests.\n" +
        "100.1a A synthetic subrule keeps hierarchy parseable.\n" +
        "903. Commander\n" +
        "903.1. A synthetic Commander rule keeps format coverage traceable.\n";

    /// <summary>The numbers of <c>rules-edition.txt</c> after the contents skip and the cut, in source order.</summary>
    private static readonly string[] EditionNumbers =
    [
        "1", "100", "100.1", "100.1a", "100.2", "7", "701", "701.1", "701.2", "701.2a", "701.3", "701.3a",
        "702", "702.1", "702.2", "702.2a", "702.2b", "702.3", "702.3a", "702.4", "702.4a", "702.5", "702.5a",
        "702.6", "702.6a", "702.6b",
    ];

    [Fact]
    public void ParsesStructuralEntries()
    {
        Assert.True(RulesetStructureParser.TryParse(Fixture, out var entries));

        Assert.Equal(5, entries.Length);
        Assert.Equal(2, entries.Count(static entry => entry.Title is not null));
        Assert.Equal(["100", "100.1", "100.1a", "903", "903.1"], entries.Select(static entry => entry.Number));
        Assert.Equal([null, "100", "100.1", null, "903"], entries.Select(static entry => entry.ParentNumber));
        Assert.Equal(["General", null, null, "Commander", null], entries.Select(static entry => entry.Title));
        Assert.Equal([1L, 2L, 3L, 1L, 2L], entries.Select(static entry => entry.Depth));
        Assert.Equal([0L, 1L, 2L, 3L, 4L], entries.Select(static entry => entry.OrderIndex));
        Assert.All(entries, static entry => Assert.Matches("^[0-9a-f]{64}$", entry.EntryDigest));
        Assert.Equal(
            [
                "General",
                "These synthetic rules exist only for tests.",
                "A synthetic subrule keeps hierarchy parseable.",
                "Commander",
                "A synthetic Commander rule keeps format coverage traceable.",
            ],
            entries.Select(static entry => entry.Body));
        Assert.All(entries, static entry => Assert.Empty(entry.Examples));
    }

    [Fact]
    public void TheVersionIsStructuralV2() => Assert.Equal("structural-v2", RulesetStructureParser.Version);

    [Fact]
    public void ComputesEachEntryDigestFromItsTrimmedLine()
    {
        Assert.True(RulesetStructureParser.TryParse("  100. General  \n", out var entries));

        var entry = Assert.Single(entries);
        Assert.Equal(Digest("100. General"), entry.EntryDigest);
    }

    [Fact]
    public void ParsesTheSameStructureAcrossLineBreakStyles()
    {
        Assert.True(RulesetStructureParser.TryParse(Fixture, out var expected));
        Assert.True(RulesetStructureParser.TryParse(Fixture.Replace("\n", "\r\n", StringComparison.Ordinal), out var crlf));

        Assert.Equal(5, crlf.Length);
        Assert.Equal(expected, crlf);

        var edition = Edition("rules-edition.txt");
        Assert.Equal(edition.Entries, Parse(edition.Text.ReplaceLineEndings("\r\n")).Entries);
    }

    [Fact]
    public void RejectsTextWithNoRuleEntries()
    {
        Assert.False(RulesetStructureParser.TryParse("not a rules document", out var entries));
        Assert.Empty(entries);
    }

    [Fact]
    public void CapturesTextContinuationLinesAndExamples()
    {
        var entries = Edition("rules-edition.txt").ByNumber;

        Assert.Equal(
            "Placeholder text for a general subrule.\nPlaceholder continuation text for the general subrule.",
            entries["100.1a"].Body);
        Assert.Empty(entries["100.1a"].Examples);
        Assert.Equal("Placeholder text for a second general rule.", entries["100.2"].Body);
        Assert.Equal(["Example: Placeholder example text for the second general rule."], entries["100.2"].Examples);
        Assert.Equal("Glimmerstride", entries["702.2"].Body);
        Assert.Null(entries["702.2"].Title);
        Assert.Equal("Placeholder text for a Glimmerstride subrule.", entries["702.2a"].Body);
        Assert.Equal(
            ["Example: Placeholder first example text for Glimmerstride.", "Example: Placeholder second example text for Glimmerstride."],
            entries["702.2a"].Examples);
        Assert.Empty(entries["702.2b"].Examples);
        Assert.Equal("Placeholder Keyword Abilities", entries["702"].Body);
        Assert.Equal("Placeholder Keyword Abilities", entries["702"].Title);
    }

    [Fact]
    public void AContinuationLineLeavesTheEntryDigestOnTheNumberedLine()
    {
        var entries = Edition("rules-edition.txt").ByNumber;

        Assert.Equal(Digest("100.1a Placeholder text for a general subrule."), entries["100.1a"].EntryDigest);
        Assert.Equal(Digest("100.2. Placeholder text for a second general rule."), entries["100.2"].EntryDigest);
    }

    [Fact]
    public void BlankLinesAreDropped()
    {
        var entries = Edition("rules-edition.txt").Entries;

        Assert.All(entries, static entry =>
        {
            Assert.DoesNotContain("\n\n", entry.Body, StringComparison.Ordinal);
            Assert.False(entry.Body.EndsWith('\n'));
            Assert.All(entry.Examples, static example => Assert.StartsWith("Example: ", example, StringComparison.Ordinal));
        });
        Assert.Equal(1, entries.Count(static entry => entry.Body.Contains('\n', StringComparison.Ordinal)));
    }

    [Fact]
    public void SkipsTheTableOfContents()
    {
        var edition = Edition("rules-edition.txt");

        Assert.Equal(EditionNumbers, edition.Entries.Select(static entry => entry.Number));
        Assert.Equal(13L, edition.ByNumber["1"].OrderIndex);
        Assert.Equal(15L, edition.ByNumber["100"].OrderIndex);
        Assert.Equal(42L, edition.ByNumber["702"].OrderIndex);
        Assert.Equal(edition.Entries.OrderBy(static entry => entry.OrderIndex), edition.Entries);
        Assert.Equal(Digest("100. Placeholder General"), edition.ByNumber["100"].EntryDigest);
    }

    [Fact]
    public void DropsLinesAndNumberedSensesAfterTheLastSubrule()
    {
        var edition = Edition("rules-edition.txt");
        var last = edition.Entries[^1];

        Assert.Equal("702.6b", last.Number);
        Assert.Equal(74L, last.OrderIndex);
        Assert.Equal("Placeholder text for the last subrule of this edition.", last.Body);
        Assert.Empty(last.Examples);
        Assert.DoesNotContain("2", edition.ByNumber.Keys);
        Assert.Equal("Placeholder Concepts", edition.ByNumber["1"].Body);
        Assert.All(edition.Entries, static entry =>
            Assert.DoesNotContain("glossary", entry.Body, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void KeepsTheFirstRemainingOccurrenceWithItsExamples()
    {
        var entries = Parse(
            "100. Placeholder General\n" +
            "100.1. Placeholder first text.\n" +
            "Example: Placeholder first example.\n" +
            "100.1. Placeholder second text.\n" +
            "Placeholder second continuation.\n" +
            "Example: Placeholder second example.\n" +
            "100.2. Placeholder third text.\n").Entries;

        Assert.Equal(["100", "100.1", "100.2"], entries.Select(static entry => entry.Number));
        Assert.Equal("Placeholder first text.", entries[1].Body);
        Assert.Equal(["Example: Placeholder first example."], entries[1].Examples);
        Assert.Equal(1L, entries[1].OrderIndex);
    }

    [Fact]
    public void AFileWithNoTableOfContentsSkipsNothing()
    {
        var edition = Edition("rules-edition-no-contents.txt");

        Assert.Equal(["1", "100", "100.1", "100.1a", "702", "702.1", "702.2", "702.2a"], edition.Entries.Select(static entry => entry.Number));
        Assert.Equal([4L, 6L, 8L, 12L, 14L, 16L, 18L, 20L], edition.Entries.Select(static entry => entry.OrderIndex));
        Assert.Equal(["Example: Placeholder example text for the general rule."], edition.ByNumber["100.1"].Examples);
        Assert.Equal("Placeholder Concepts", edition.ByNumber["1"].Body);
        Assert.Equal("Placeholder text for the last subrule of this edition.", edition.ByNumber["702.2a"].Body);
        Assert.DoesNotContain("2", edition.ByNumber.Keys);
    }

    [Fact]
    public void AFileWithNoSubruleSkipsAndCutsNothing()
    {
        var entries = Parse(
            "Placeholder front matter.\n" +
            "1. Placeholder Alpha\n" +
            "100. Placeholder Beta\n" +
            "1. Placeholder Alpha again\n" +
            "Placeholder line under a repeated number.\n" +
            "200. Placeholder Gamma\n" +
            "Placeholder tail line.\n" +
            "Example: Placeholder tail example.\n").Entries;

        Assert.Equal(["1", "100", "200"], entries.Select(static entry => entry.Number));
        Assert.Equal([1L, 2L, 5L], entries.Select(static entry => entry.OrderIndex));
        Assert.Equal(["Placeholder Alpha", "Placeholder Beta", "Placeholder Gamma\nPlaceholder tail line."], entries.Select(static entry => entry.Body));
        Assert.Equal(["Example: Placeholder tail example."], entries[2].Examples);
    }

    [Fact]
    public void TheRenumberedEditionMovesOnlyOneMechanic()
    {
        var edition = Edition("rules-edition.txt");
        var renumbered = Edition("rules-edition-renumbered.txt");

        Assert.Equal("Moonwake", renumbered.ByNumber["702.7"].Body);
        Assert.DoesNotContain("702.6", renumbered.ByNumber.Keys);
        Assert.Equal(edition.Entries.Select(static entry => entry.Body), renumbered.Entries.Select(static entry => entry.Body));
        Assert.Equal(
            ["702.6", "702.6a", "702.6b"],
            edition.Entries.Zip(renumbered.Entries).Where(static pair => pair.First.Number != pair.Second.Number).Select(static pair => pair.First.Number));
    }

    [Fact]
    public void AnEntryPrintsNoTitleTextOrExamples()
    {
        var entry = new RulesetRuleEntry
        {
            Number = "702.2a",
            ParentNumber = "702.2",
            Title = "Placeholder title",
            Depth = 2,
            OrderIndex = 7,
            EntryDigest = "abc123",
            Body = "Placeholder body text.",
            Examples = ["Example: Placeholder example text."],
        };

        var printed = entry.ToString();

        Assert.Equal(
            "RulesetRuleEntry { Number = 702.2a, ParentNumber = 702.2, Depth = 2, OrderIndex = 7, EntryDigest = abc123, ExampleCount = 1 }",
            printed);
        Assert.DoesNotContain("Placeholder", printed, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultExamplesAreStoredAsEmpty()
    {
        var withDefault = new RulesetRuleEntry { Number = "702.2", EntryDigest = "abc123", Body = "Placeholder.", Examples = default };
        var withEmpty = withDefault with { Examples = [] };

        Assert.False(withDefault.Examples.IsDefault);
        Assert.Equal(withEmpty, withDefault);
    }

    private static string Digest(string line) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(line)));

    private static ParsedEdition Edition(string name) =>
        Parse(File.ReadAllText(Path.Combine(RepositoryPaths.Root, "tests", "Fixtures", "glossary", name)));

    private static ParsedEdition Parse(string text)
    {
        Assert.True(RulesetStructureParser.TryParse(text, out var entries));
        return new ParsedEdition(text, entries);
    }

    private sealed record ParsedEdition(string Text, ImmutableArray<RulesetRuleEntry> Entries)
    {
        public IReadOnlyDictionary<string, RulesetRuleEntry> ByNumber { get; } =
            Entries.ToDictionary(static entry => entry.Number, StringComparer.Ordinal);
    }
}
