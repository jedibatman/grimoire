using Grimoire.Server.Features.Catalog.Internal.Reading;

namespace Grimoire.Server.IntegrationTests.Catalog.Keywords;

/// <summary>
/// Keyword equality and the spelling expansion (add-mechanic-glossary design Decision 10): request
/// keywords are trimmed and lowered with <see cref="string.ToLowerInvariant"/>, then matched
/// ordinally against the lowered stored spellings to give the exact spellings the search compares.
/// Pure unit tests: no host.
/// </summary>
public sealed class CatalogKeywordSpellingTests
{
    // Synthetic keywords: a non-ASCII lowercase letter in storage, and its uppercase form in a request.
    private const string StoredNonAscii = "Skjærstep";
    private const string RequestedNonAscii = "SKJÆRSTEP";

    private static readonly string[] Stored = ["Flying", "flying", "Swampwalk", "Swampwalkers", "Islandwalk", StoredNonAscii, "Family Gathering", "Family gathering"];

    [Fact]
    public void RequestKeywordsAreTrimmedLoweredAndDeduplicatedInOrder()
    {
        Assert.Equal(
            ["swampwalk", "islandwalk", "skjærstep"],
            CatalogKeywords.Normalize([" Swampwalk ", "　", "", "ISLANDWALK", "swampWALK", RequestedNonAscii]));
    }

    [Fact]
    public void AnUppercaseNonAsciiLetterLowersWithTheInvariantCulture()
    {
        Assert.Equal(StoredNonAscii.ToLowerInvariant(), CatalogKeywords.Key(RequestedNonAscii));
        Assert.Equal([StoredNonAscii], Expand(RequestedNonAscii));
    }

    [Fact]
    public void EverySpellingEqualToAKeyIsReturnedInOrdinalOrder()
    {
        Assert.Equal(["Flying", "flying"], Expand("FLYING"));
        Assert.Equal(["Family Gathering", "Family gathering"], Expand("family gathering"));
        Assert.Equal(["Islandwalk", "Swampwalk"], Expand("swampwalk", "Islandwalk", "SWAMPWALK"));
    }

    [Theory]
    [InlineData("walk")]
    [InlineData("swamp")]
    [InlineData("swampwalker")]
    [InlineData("swampwalk ")]
    [InlineData("Swampwalk\u0000")]
    public void OnlyAWholeEqualSpellingMatches(string requested)
    {
        // Expand takes normalized keys, so a trailing space here is not trimmed away.
        Assert.Empty(CatalogKeywords.Expand(CatalogKeywords.Index(Stored), [requested.ToLowerInvariant()]));
    }

    [Fact]
    public void TheIndexGroupsSpellingsByKeyAndDropsDuplicates()
    {
        var index = CatalogKeywords.Index([.. Stored, "Flying"]);

        Assert.Equal(["Flying", "flying"], index["flying"]);
        Assert.Equal(6, index.Count);
    }

    private static string[] Expand(params string[] requested)
    {
        return CatalogKeywords.Expand(CatalogKeywords.Index(Stored), CatalogKeywords.Normalize(requested));
    }
}
