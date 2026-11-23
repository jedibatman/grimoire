using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// Search-text rules and the Elixir text semantics they port (design Decision 4 parity
/// hazards and target fix 1), plus the read service's criteria and page-meta helpers.
/// Pure unit tests: no database.
/// </summary>
public sealed class CatalogReadSearchRuleTests
{
    [Theory]
    [InlineData("ΟΔΥΣΣΕΥΣ", "οδυσσευσ")]
    [InlineData("İstanbul", "i̇stanbul")]
    [InlineData("JÖTUN", "jötun")]
    [InlineData("Straße", "straße")]
    [InlineData("\U00010400", "\U00010428")]
    public void DowncaseFollowsElixirDefaultMode(string value, string expected)
    {
        // Elixir's default String.downcase maps every sigma to σ (no final-sigma context)
        // and İ to i + U+0307, and lowercases astral letters such as Deseret.
        Assert.Equal(expected, CatalogText.Downcase(value));
    }

    /// <summary>
    /// Expected values come from Elixir 1.20.5 (Unicode 17) <c>String.upcase/1</c>: the
    /// unconditional SpecialCasing expansions, dotless i, every sigma to capital sigma,
    /// and İ left as it is.
    /// </summary>
    [Theory]
    [InlineData("neo", "NEO")]
    [InlineData("ß", "SS")]
    [InlineData("straße", "STRASSE")]
    [InlineData("ŉ", "ʼN")]
    [InlineData("ﬁ", "FI")]
    [InlineData("ﬃ", "FFI")]
    [InlineData("ﬆ", "ST")]
    [InlineData("İ", "İ")]
    [InlineData("ı", "I")]
    [InlineData("ς", "Σ")]
    [InlineData("σας", "ΣΑΣ")]
    [InlineData("ΐ", "Ϊ́")]
    [InlineData("ᾳ", "ΑΙ")]
    [InlineData("և", "ԵՒ")]
    [InlineData("ǅ", "Ǆ")]
    [InlineData("ǆ", "Ǆ")]
    [InlineData("\U00010428", "\U00010400")]
    [InlineData("", "")]
    public void UpcaseFollowsElixirDefaultMode(string value, string expected)
    {
        Assert.Equal(expected, CatalogText.Upcase(value));
    }

    [Fact]
    public void CaseChangesKeepUnpairedSurrogatesForTheStorabilityCheck()
    {
        // A fact rather than a theory: lone surrogates do not survive theory-data
        // serialization. Elixir passes undecodable input through its case functions.
        Assert.Equal("A\uD800B", CatalogText.Upcase("a\uD800b"));
        Assert.Equal("\uDC00SS", CatalogText.Upcase("\uDC00ß"));
        Assert.Equal("a\uD800b", CatalogText.Downcase("A\uD800B"));
        Assert.False(CatalogSearchProductRule.IsStorable(CatalogSearchProductRule.NormalizeQuery("Bo\uD800lt")!));
    }

    [Theory]
    [InlineData("extended_art", "Extended_art")]
    [InlineData("SHOWCASE", "Showcase")]
    [InlineData("ßa", "Ssa")]
    [InlineData("ǆemal", "ǅemal")]
    [InlineData("", "")]
    public void CapitalizeTitleCasesTheFirstLetterAndLowersTheRest(string value, string expected)
    {
        Assert.Equal(expected, CatalogText.Capitalize(value));
    }

    [Fact]
    public void BinaryOrderComparesCodePointsNotUtf16Units()
    {
        // U+FFFD sorts before the astral U+1D538 by code point, although its UTF-16 unit
        // (0xFFFD) is above the astral character's high surrogate (0xD835).
        Assert.True(string.CompareOrdinal("�", "\U0001D538") > 0);
        Assert.True(CatalogText.CompareBinary("�", "\U0001D538") < 0);
        Assert.True(CatalogText.CompareBinary("LDG", "PVW") < 0);
        Assert.True(CatalogText.CompareBinary("Z", "a") < 0);
        Assert.Equal(0, CatalogText.CompareBinary("SOI", "SOI"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  \t ", null)]
    [InlineData("*", null)]
    [InlineData(" * ", null)]
    [InlineData("**", "**")]
    [InlineData("  Lightning BOLT ", "lightning bolt")]
    [InlineData("ΟΔΥΣΣΕΥΣ", "οδυσσευσ")]
    public void NormalizeQueryTrimsLowercasesAndBrowsesBlankOrStar(string? query, string? expected)
    {
        Assert.Equal(expected, CatalogSearchProductRule.NormalizeQuery(query));
    }

    [Theory]
    [InlineData("the lightning bolt of doom", new[] { "lightning", "bolt", "doom" })]
    [InlineData("bolt bolt BOLT", new[] { "bolt" })]
    [InlineData("jötun-grunt", new[] { "jötun", "grunt" })]
    [InlineData("séance", new[] { "séance" })]
    [InlineData("paged card 01", new[] { "paged", "card", "01" })]
    [InlineData("%", new string[0])]
    [InlineData("the of and", new string[0])]
    [InlineData("ΟΔΥΣΣΕΥΣ, who", new[] { "οδυσσευσ", "who" })]
    [InlineData("a\U0001D7D8b", new[] { "a\U0001D7D8b" })]
    public void TokensAreUnicodeAlphanumericRunsWithoutStopWords(string query, string[] expected)
    {
        Assert.Equal(expected, CatalogSearchProductRule.Tokens(query));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(7, 6)]
    public void RequiredTokenMatchesIsEveryTokenUpToTwoThenNMinusOneAtLeastTwo(int tokens, int expected)
    {
        Assert.Equal(expected, CatalogSearchProductRule.RequiredTokenMatches(tokens));
    }

    [Theory]
    [InlineData("bolt", "%bolt%")]
    [InlineData("%", "%\\%%")]
    [InlineData("_", "%\\_%")]
    [InlineData("\\", "%\\\\%")]
    [InlineData("100% under_score\\", "%100\\% under\\_score\\\\%")]
    public void ContainsPatternEscapesWildcardsAndTheEscape(string value, string expected)
    {
        // Target fix 1: Phoenix interpolated the value unescaped.
        Assert.Equal(expected, CatalogSearchProductRule.ContainsPattern(value));
    }

    [Fact]
    public void IsStorableRejectsNulAndUnpairedSurrogates()
    {
        // A fact rather than a theory: lone surrogates do not survive theory-data
        // serialization.
        Assert.True(CatalogSearchProductRule.IsStorable("plain"));
        Assert.True(CatalogSearchProductRule.IsStorable("\U0001D538"));
        Assert.False(CatalogSearchProductRule.IsStorable("a\0b"));
        Assert.False(CatalogSearchProductRule.IsStorable("\uD800"));
        Assert.False(CatalogSearchProductRule.IsStorable("a\uDC00"));
        Assert.False(CatalogSearchProductRule.IsStorable("\uD835x"));
        Assert.False(CatalogSearchProductRule.IsStorable("\uDC00\uD800"));
    }

    [Fact]
    public void ANulInTheQueryOrAColorMakesTheSearchMatchNothing()
    {
        Assert.Null(CatalogReadService.Criteria(CatalogReadTestHost.Search("q=bo%00lt")));
        Assert.Null(CatalogReadService.Criteria(CatalogReadTestHost.Search("colors[]=%00")));
        Assert.Null(CatalogReadService.Criteria(CatalogReadTestHost.Search("colors[]=W&colors[]=U%00")));
    }

    [Fact]
    public void AnUnstorableSetRarityOrTypeIsADroppedAlternative()
    {
        var criteria = CatalogReadService.Criteria(CatalogReadTestHost.Search(
            "sets[]=L%00DG&sets[]=LDG&rarities[]=rare%00&rarities[]=common&types[]=elf%00&types[]=human"));

        Assert.NotNull(criteria);
        Assert.Equal(["LDG"], criteria.Sets);
        Assert.Equal(["common"], criteria.Rarities);
        Assert.Equal(["human"], criteria.Types);
    }

    [Theory]
    [InlineData("sets[]=L%00DG")]
    [InlineData("rarities[]=rare%00")]
    [InlineData("types[]=elf%00")]
    public void AFilterMadeOnlyOfUnstorableValuesMatchesNothing(string query)
    {
        Assert.Null(CatalogReadService.Criteria(CatalogReadTestHost.Search(query)));
    }

    [Fact]
    public void CriteriaCarryNormalizedQueryTokensAndPrintFilterState()
    {
        var search = CatalogReadService.Criteria(CatalogReadTestHost.Search("q=%20The%20Lightning%20BOLT%20"))!;
        Assert.Equal("the lightning bolt", search.Query);
        Assert.Equal(["lightning", "bolt"], search.Tokens);
        Assert.False(search.PrintFiltersActive);

        var browse = CatalogReadService.Criteria(CatalogReadTestHost.Search("q=*&rarities[]=Mythic"))!;
        Assert.Null(browse.Query);
        Assert.Empty(browse.Tokens);
        Assert.True(browse.PrintFiltersActive);

        Assert.True(CatalogReadService.Criteria(CatalogReadTestHost.Search("sets[]=ldg"))!.PrintFiltersActive);
        Assert.False(CatalogReadService.Criteria(CatalogReadTestHost.Search("colors[]=U&types[]=elf"))!.PrintFiltersActive);
    }

    [Theory]
    [InlineData(-1L, 0)]
    [InlineData(0L, 0)]
    [InlineData(81L, 81)]
    [InlineData(2_147_483_647L, int.MaxValue)]
    [InlineData(2_147_483_648L, int.MaxValue)]
    [InlineData(long.MaxValue, int.MaxValue)]
    public void SixtyFourBitCountsClampToTheThirtyTwoBitMetaFields(long value, int expected)
    {
        Assert.Equal(expected, CatalogReadService.ClampToInt32(value));
    }
}
