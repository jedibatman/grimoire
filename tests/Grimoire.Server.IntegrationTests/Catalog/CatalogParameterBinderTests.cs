using Grimoire.Server.Features.Catalog.Internal.Http;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Microsoft.AspNetCore.Http;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The catalog query-string and identifier binder (public-api
/// <c>MTG Catalog Search Contract</c>). Pure unit tests: no host.
/// </summary>
public sealed class CatalogParameterBinderTests
{
    /// <summary>U+1D538, two UTF-16 units and one code point.</summary>
    private const string Astral = "\U0001D538";

    private static CatalogSearchRequest Bind(string query)
    {
        var binding = CatalogParameterBinder.BindSearch(new QueryString(query));
        Assert.False(binding.QueryTooLong);
        return binding.Request!;
    }

    [Fact]
    public void AnEmptyQueryStringBrowsesTheFirstPage()
    {
        var request = Bind("");

        Assert.Null(request.Query);
        Assert.Equal(CatalogSearchMode.Browse, request.Mode);
        Assert.Equal(1, request.Page);
        Assert.Equal(0, request.Offset);
        Assert.Empty(request.Sets);
        Assert.Empty(request.Rarities);
        Assert.Empty(request.Colors);
        Assert.Empty(request.Types);
        Assert.Empty(request.Keywords);
    }

    [Theory]
    [InlineData("?q=", null)]
    [InlineData("?q=%20%20", null)]
    [InlineData("?q=*", null)]
    [InlineData("?q=%20*%20", null)]
    [InlineData("?q=%20Lightning%20Bolt%20", "Lightning Bolt")]
    [InlineData("?q=Lightning+Bolt", "Lightning Bolt")]
    [InlineData("?q=**", "**")]
    [InlineData("?q=first&q=second", "second")]
    [InlineData("?q=Bolt&q=", null)]
    public void SearchTextIsTrimmedAndStarOrBlankBrowses(string query, string? expected)
    {
        var request = Bind(query);

        Assert.Equal(expected, request.Query);
        Assert.Equal(expected is null ? CatalogSearchMode.Browse : CatalogSearchMode.Search, request.Mode);
    }

    /// <summary>The bound counts code points after trimming: 200 astral characters pass, 201 do not.</summary>
    [Fact]
    public void SearchTextBoundCountsCodePointsAfterTrimming()
    {
        var atBound = string.Concat(Enumerable.Repeat(Astral, 200));
        var overBound = atBound + Astral;
        Assert.Equal(400, atBound.Length);

        var accepted = Bind("?q=" + Uri.EscapeDataString($"  {atBound}  "));
        Assert.Equal(atBound, accepted.Query);
        Assert.Equal(200, CatalogParameterBinder.CountCodePoints(accepted.Query!));

        Assert.True(CatalogParameterBinder.BindSearch(new QueryString("?q=" + Uri.EscapeDataString(overBound))).QueryTooLong);
        Assert.False(CatalogParameterBinder.BindSearch(new QueryString("?q=" + new string('a', 200))).QueryTooLong);
        Assert.True(CatalogParameterBinder.BindSearch(new QueryString("?q=" + new string('a', 201))).QueryTooLong);

        // Leading and trailing whitespace does not count.
        Assert.False(CatalogParameterBinder.BindSearch(
            new QueryString("?q=" + Uri.EscapeDataString($"   {new string('a', 200)}   "))).QueryTooLong);
    }

    [Theory]
    [InlineData(null, 1)]
    [InlineData("", 1)]
    [InlineData("1", 1)]
    [InlineData("2", 2)]
    [InlineData("007", 7)]
    [InlineData("2147483647", 2147483647)]
    [InlineData("2147483648", 1)]
    [InlineData("99999999999999999999", 1)]
    [InlineData("0", 1)]
    [InlineData("-1", 1)]
    [InlineData("+2", 1)]
    [InlineData(" 2", 1)]
    [InlineData("2 ", 1)]
    [InlineData("2junk", 1)]
    [InlineData("2.0", 1)]
    [InlineData("1e3", 1)]
    [InlineData("٢", 1)]
    [InlineData("abc", 1)]
    public void PageBindsOnlyAsciiDigitsInRange(string? value, int expected)
    {
        Assert.Equal(expected, CatalogParameterBinder.BindPage(value));
    }

    [Fact]
    public void TheLastPageValueWinsAndTheOffsetIsSixtyFourBit()
    {
        Assert.Equal(3, Bind("?page=2&page=3").Page);
        Assert.Equal(1, Bind("?page=2&page=2junk").Page);

        var last = Bind("?page=2147483647");
        Assert.Equal((2147483647L - 1) * 20, last.Offset);
    }

    /// <summary>Bracket and plain repeated keys bind to one array in request order.</summary>
    [Fact]
    public void BracketAndPlainKeysBindToOneOrderedArray()
    {
        Assert.Equal(["NEO", "MOM"], Bind("?sets[]=neo&sets[]=mom").Sets);
        Assert.Equal(["NEO", "MOM"], Bind("?sets=neo&sets=mom").Sets);
        Assert.Equal(["NEO", "MOM", "DMU"], Bind("?sets[]=neo&sets=mom&sets%5B%5D=dmu").Sets);
        Assert.Equal(["W", "U"], Bind("?colors=w&q=x&colors[]=u").Colors);
        Assert.Equal(["swampwalk", "islandwalk"], Bind("?keywords[]=Swampwalk&keywords[]=Islandwalk").Keywords);
        Assert.Equal(["swampwalk", "islandwalk"], Bind("?keywords=Swampwalk&keywords=Islandwalk").Keywords);
        Assert.Equal(["flying", "swampwalk", "islandwalk"], Bind("?keywords=Flying&keywords[]=Swampwalk&keywords%5B%5D=Islandwalk").Keywords);
    }

    /// <summary>
    /// Keywords are trimmed, blanks dropped, lowered with <see cref="string.ToLowerInvariant"/> for
    /// keyword equality, and deduplicated after lowering, keeping the first in request order
    /// (add-mechanic-glossary design Decision 10).
    /// </summary>
    [Fact]
    public void KeywordsAreTrimmedLoweredAndDeduplicated()
    {
        var request = Bind(
            "?keywords[]=%20Cumulative%20upkeep%20&keywords[]=&keywords[]=%E3%80%80&keywords[]=FLYING" +
            "&keywords[]=cumulative%20UPKEEP&keywords[]=Flying");

        Assert.Equal(["cumulative upkeep", "flying"], request.Keywords);
    }

    /// <summary>A synthetic keyword with an uppercase non-ASCII letter lowers with the invariant culture.</summary>
    [Fact]
    public void KeywordsLowerANonAsciiLetterWithTheInvariantCulture()
    {
        var request = Bind("?keywords[]=SKJ%C3%86RSTEP&keywords[]=skj%C3%A6rstep&keywords[]=%C4%B0nkwell");

        Assert.Equal(["skjærstep", "İnkwell".ToLowerInvariant()], request.Keywords);
        Assert.Empty(request.Types);
    }

    [Fact]
    public void ArrayValuesAreTrimmedBlankDroppedCaseNormalizedAndDeduplicated()
    {
        var request = Bind(
            "?sets[]=%20neo%20&sets[]=&sets[]=%20&sets[]=NEO&sets[]=Neo" +
            "&rarities[]=Rare&rarities[]=rare&rarities[]=%20MYTHIC" +
            "&colors[]=g&colors[]=G&colors[]=c" +
            "&types[]=Legendary%20Creature&types[]=%20legendary%20creature%20");

        Assert.Equal(["NEO"], request.Sets);
        Assert.Equal(["rare", "mythic"], request.Rarities);
        Assert.Equal(["G", "C"], request.Colors);
        Assert.Equal(["legendary creature"], request.Types);
    }

    /// <summary>
    /// Sets and colors are upper-cased and rarities and types lower-cased with full Unicode
    /// default case mapping (no locale), and duplicates are removed after that transform.
    /// </summary>
    [Fact]
    public void ArrayValuesUseFullUnicodeCaseMapping()
    {
        var request = Bind(
            "?sets[]=stra%C3%9Fe&sets[]=STRASSE&sets[]=%EF%AC%81&sets[]=%C4%B1&sets[]=%C4%B0" +
            "&colors[]=%C3%9F&colors[]=ss" +
            "&rarities[]=%C4%B0&rarities[]=%CE%A3%CE%91%CE%A3" +
            "&types[]=%CE%9F%CE%94%CE%A5%CE%A3%CE%A3%CE%95%CE%A5%CE%A3&types[]=%CE%BF%CE%B4%CF%85%CF%83%CF%83%CE%B5%CF%85%CF%83");

        Assert.Equal(["STRASSE", "FI", "I", "İ"], request.Sets);
        Assert.Equal(["SS"], request.Colors);
        Assert.Equal(["i̇", "σασ"], request.Rarities);
        Assert.Equal(["οδυσσευσ"], request.Types);
    }

    /// <summary>
    /// Trimming uses the Unicode <c>White_Space</c> set, not .NET's: U+001C through U+001F,
    /// U+200B, and U+FEFF survive, and Unicode spaces such as U+00A0 and U+3000 go.
    /// </summary>
    [Theory]
    [InlineData("%1F", "\u001F")]
    [InlineData("%1Cbolt%1D", "\u001Cbolt\u001D")]
    [InlineData("%E2%80%8Bbolt", "\u200Bbolt")]
    [InlineData("%EF%BB%BFbolt", "\uFEFFbolt")]
    [InlineData("%C2%A0bolt%E3%80%80", "bolt")]
    [InlineData("%E3%80%80%C2%A0", null)]
    public void TrimmingUsesTheUnicodeWhitespaceSet(string encoded, string? expected)
    {
        var request = Bind("?q=" + encoded + "&types[]=" + encoded);

        Assert.Equal(expected, request.Query);
        Assert.Equal(expected is null ? [] : [expected.ToLowerInvariant()], request.Types);
    }

    [Theory]
    [InlineData("?unknown=1&sets[x]=neo&set=neo&sets[][]=neo&SETS=neo&Q=bolt&utf8=%E2%9C%93")]
    [InlineData("?filter[sets]=neo&page[number]=2")]
    [InlineData("?keyword=Flying&keywords[x]=Flying&KEYWORDS=Flying&keywords[][]=Flying")]
    public void UnknownAndMisspelledKeysAreIgnored(string query)
    {
        var request = Bind(query);

        Assert.Null(request.Query);
        Assert.Equal(1, request.Page);
        Assert.Empty(request.Sets);
        Assert.Empty(request.Rarities);
        Assert.Empty(request.Colors);
        Assert.Empty(request.Types);
        Assert.Empty(request.Keywords);
    }

    [Theory]
    [InlineData("20000000-0000-0000-0000-000000000001")]
    [InlineData("2000000A-000B-000C-000D-00000000000E")]
    [InlineData("2000000a-000b-000c-000d-00000000000e")]
    public void HyphenatedUuidIdentifiersBind(string value)
    {
        var identifier = CatalogParameterBinder.BindIdentifier(value);

        Assert.NotNull(identifier);
        Assert.Equal(Guid.Parse(value), identifier.Value.Value);
        Assert.Equal(value.ToLowerInvariant(), identifier.Value.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("20000000000000000000000000000001")]
    [InlineData("{20000000-0000-0000-0000-000000000001}")]
    [InlineData("(20000000-0000-0000-0000-000000000001)")]
    [InlineData("20000000-0000-0000-0000-00000000000g")]
    [InlineData("20000000-0000-0000-0000-0000000000011")]
    [InlineData(" 20000000-0000-0000-0000-000000000001")]
    [InlineData("20000000-0000-0000-0000-000000000001 ")]
    [InlineData("0x20000000-0000-0000-0000-00000001")]
    [InlineData("1")]
    public void EveryOtherIdentifierFormIsMalformed(string? value)
    {
        Assert.Null(CatalogParameterBinder.BindIdentifier(value));
    }
}
