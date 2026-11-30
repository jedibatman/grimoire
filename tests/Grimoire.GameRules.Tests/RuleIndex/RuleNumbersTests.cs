namespace Grimoire.GameRules.Tests.RuleIndex;

/// <summary>The rule-number format, its ancestors, the coverage relation, and both attributes' traits.</summary>
public sealed class RuleNumbersTests
{
    [Theory]
    [InlineData("100")]
    [InlineData("704")]
    [InlineData("704.5")]
    [InlineData("704.5g")]
    [InlineData("903.9a")]
    [InlineData("702.120")]
    [InlineData("100.1a")]
    public void AcceptsRuleNumbers(string number) => Assert.True(RuleNumbers.IsValid(number));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("7")]
    [InlineData("70")]
    [InlineData("7045")]
    [InlineData("099")]
    [InlineData("704.")]
    [InlineData("704.0")]
    [InlineData("704.05")]
    [InlineData("704.5G")]
    [InlineData("704.5gg")]
    [InlineData("704g")]
    [InlineData("704.5.1")]
    [InlineData(" 704")]
    [InlineData("704 ")]
    [InlineData("704\n")]
    [InlineData("７０４")]
    public void RefusesAnythingElse(string? number) => Assert.False(RuleNumbers.IsValid(number));

    [Fact]
    public void ListsTheNumberAndEachAncestorMostSpecificFirst()
    {
        Assert.Equal(["704.5g", "704.5", "704"], RuleNumbers.SelfAndAncestors("704.5g"));
        Assert.Equal(["702.120", "702"], RuleNumbers.SelfAndAncestors("702.120"));
        Assert.Equal(["704"], RuleNumbers.SelfAndAncestors("704"));
        Assert.Throws<ArgumentException>(static () => RuleNumbers.SelfAndAncestors("704g"));
    }

    [Fact]
    public void AnAnchorIsCoveredByItselfOrARuleBeneathIt()
    {
        Assert.True(RuleNumbers.Covers("704", "704.5g"));
        Assert.True(RuleNumbers.Covers("704.5", "704.5g"));
        Assert.True(RuleNumbers.Covers("704.5g", "704.5g"));
        Assert.False(RuleNumbers.Covers("704.5g", "704.5"));
        Assert.False(RuleNumbers.Covers("704.5", "704.50"));
        Assert.False(RuleNumbers.Covers("702.1", "702.12"));
        Assert.Throws<ArgumentException>(static () => RuleNumbers.Covers("70", "704"));
    }

    [Fact]
    public void TheRuleAttributeEmitsTheNumberAndEachAncestorAsRuleTraits()
    {
        Assert.Equal(
            [new("Rule", "704.5g"), new("Rule", "704.5"), new("Rule", "704")],
            new RuleAttribute("704.5g").GetTraits());
    }

    [Theory]
    [InlineData("704.5G")]
    [InlineData("")]
    [InlineData("not a rule")]
    public void TheRuleAttributeEmitsAMalformedNumberRawWithoutThrowing(string number) =>
        Assert.Equal([new KeyValuePair<string, string>("Rule", number)], new RuleAttribute(number).GetTraits());

    [Fact]
    public void TheLibraryContractMarkerEmitsRuleNone() =>
        Assert.Equal([new KeyValuePair<string, string>("Rule", "none")], new LibraryContractAttribute().GetTraits());
}
