using System.Text;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using static Grimoire.Server.IntegrationTests.Catalog.Ingestion.IngestionTestSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Ingestion;

/// <summary>
/// Set loading and Standard-family resolution, ported from Phoenix
/// <c>Grimoire.Catalog.SetFamily</c> (design Decision 7, step 2).
/// </summary>
public sealed class CatalogSetResolverTests
{
    [Fact]
    public void MembershipFollowsParentsToTheNearestCoreOrExpansionSet()
    {
        var sets = Sets(
            Set("ldg", "expansion"),
            Set("pldg", "promo", parent: "ldg"),
            Set("tpldg", "token", parent: "pldg"),
            Set("cmd", "commander"),
            Set("orphan", "promo", parent: "missing"));

        Assert.Equal(("LDG", true, true), Family(sets, "LDG"));
        Assert.Equal(("LDG", false, true), Family(sets, "PLDG"));
        Assert.Equal(("LDG", false, true), Family(sets, "TPLDG"));
        Assert.Equal((null, false, false), Family(sets, "CMD"));
        Assert.Equal((null, false, false), Family(sets, "ORPHAN"));
        Assert.Equal("LDG", sets.Find("PLDG")!.ParentSetCode);
    }

    [Fact]
    public void AParentCycleResolvesToNoRoot()
    {
        var sets = Sets(Set("aaa", "promo", parent: "bbb"), Set("bbb", "promo", parent: "aaa"), Set("ccc", "token", parent: "ccc"));

        Assert.Equal((null, false, false), Family(sets, "AAA"));
        Assert.Equal((null, false, false), Family(sets, "BBB"));
        Assert.Equal((null, false, false), Family(sets, "CCC"));
    }

    [Fact]
    public void ARepeatedCodeKeepsItsLastRowAndCountsOnce()
    {
        var sets = Sets(Set("ldg", "expansion", name: "First"), Set("LDG", "core", name: "Last"));

        Assert.Equal(1, sets.Count);
        Assert.Equal("Last", sets.Find("LDG")!.Name);
        Assert.True(sets.Find("LDG")!.IsMainlineStandardRelease);
    }

    [Fact]
    public void ARowWithoutACodeIsKeptSoItsUpsertFailsTheImport()
    {
        var codeless = Set("x", "promo");
        codeless.Remove("code");
        codeless.Remove("name");
        var sets = Sets(codeless, Set("ldg"));

        Assert.Equal(2, sets.Count);
        var row = Assert.Single(sets.Rows, static set => set.Code is null);
        Assert.Null(row.Name);
    }

    [Fact]
    public void NormalizationFollowsPhoenix()
    {
        var set = Set("abc", "expansion", name: "Alpha");
        set["released_at"] = "bad-date";
        set["digital"] = null;
        set["card_count"] = null;
        var resolved = Sets(set).Find("ABC")!;

        Assert.Equal("Alpha", resolved.Name);
        Assert.Null(resolved.ReleasedAt);
        Assert.False(resolved.Digital);
        Assert.Null(resolved.CardCount);
        Assert.NotNull(resolved.ScryfallId);
    }

    [Theory]
    [InlineData("[{\"code\": \"a\"}]", 1)]
    [InlineData("{\"object\": \"list\", \"data\": [{\"code\": \"a\"}, {\"code\": \"b\"}]}", 2)]
    [InlineData("{\"object\": \"list\"}", 0)]
    [InlineData("\"text\"", 0)]
    public void TheSetDocumentMayBeTheResponseObjectOrItsDataArray(string json, int count)
    {
        Assert.Equal(count, CatalogSetResolver.Load(Encoding.UTF8.GetBytes(json)).Count);
    }

    [Theory]
    [InlineData("[1]", "is not a JSON object")]
    [InlineData("[{\"code\": \"a\", \"id\": \"nope\"}]", "id is not a UUID")]
    [InlineData("[{\"code\": \"a\", \"card_count\": 1.5}]", "card_count is not an integer")]
    [InlineData("[{\"code\": \"a\", \"name\": 3}]", "name is not a string")]
    [InlineData("[{\"code\": \"a\"", "not valid JSON")]
    public void ASetSourceParseFailureIsAFormatError(string json, string expected)
    {
        var error = Assert.Throws<CatalogSourceFormatException>(() => CatalogSetResolver.Load(Encoding.UTF8.GetBytes(json)));

        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCommittedSetSeedResolvesWithTheManifestCount()
    {
        var sets = CatalogSetResolver.Load(File.ReadAllBytes(Path.Combine(CommittedSeedDirectory(), "sets_seed.json")));

        Assert.Equal(1041, sets.Count);
    }

    private static (string? Root, bool Mainline, bool Member) Family(CatalogResolvedSets sets, string code)
    {
        var set = sets.Find(code)!;
        return (set.StandardReleaseRootCode, set.IsMainlineStandardRelease, set.IsStandardReleaseMember);
    }
}
