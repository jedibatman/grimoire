using System.Security.Cryptography;
using System.Text;
using Grimoire.GameRules.Provenance;

namespace Grimoire.GameRules.Tests.Provenance;

/// <summary>Rule numbering, hierarchy, headings, and line digests from synthetic rules text.</summary>
public sealed class RulesetStructureParserTests
{
    private const string Fixture =
        "100. General\n" +
        "100.1. These synthetic rules exist only for tests.\n" +
        "100.1a A synthetic subrule keeps hierarchy parseable.\n" +
        "903. Commander\n" +
        "903.1. A synthetic Commander rule keeps format coverage traceable.\n";

    [Fact]
    public void ParsesStructuralEntriesWithoutRuleBodies()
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
        Assert.Equal("structural-v1", RulesetStructureParser.Version);
    }

    [Fact]
    public void ComputesEachEntryDigestFromItsTrimmedLine()
    {
        Assert.True(RulesetStructureParser.TryParse("  100. General  \n", out var entries));

        var entry = Assert.Single(entries);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("100. General"))), entry.EntryDigest);
    }

    [Fact]
    public void ParsesTheSameStructureAcrossLineBreakStyles()
    {
        Assert.True(RulesetStructureParser.TryParse(Fixture, out var expected));
        Assert.True(RulesetStructureParser.TryParse(Fixture.Replace("\n", "\r\n", StringComparison.Ordinal), out var crlf));

        Assert.Equal(5, crlf.Length);
        Assert.Equal(expected, crlf);
    }

    [Fact]
    public void RejectsTextWithNoRuleEntries()
    {
        Assert.False(RulesetStructureParser.TryParse("not a rules document", out var entries));
        Assert.Empty(entries);
    }
}
