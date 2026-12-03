using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.RulesSupport;

namespace Grimoire.Server.IntegrationTests.Catalog.Keywords;

/// <summary>
/// One keyword browse index in memory (speed-up-mechanic-glossary design Decision 1): its keys,
/// its union in browse order, and which reads and builds it fits and replaces.
/// </summary>
public sealed class CatalogKeywordBrowseIndexSnapshotTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-4000-8000-000000000001");
    private static readonly Guid Second = Guid.Parse("00000000-0000-4000-8000-000000000002");
    private static readonly Guid Third = Guid.Parse("00000000-0000-4000-8000-000000000003");
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static readonly RulesSupportImport Older = new(Guid.Parse("10000000-0000-4000-8000-000000000001"), new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc));
    private static readonly RulesSupportImport Newer = new(Guid.Parse("10000000-0000-4000-8000-000000000002"), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void EachRowCountsOnceForAKeyAndANullElementMatchesNothing()
    {
        var snapshot = Create(Older, Today);

        Assert.Equal(3, snapshot.Count);
        Assert.Equal(2, snapshot.KeyCount);
        AssertPage(snapshot, ["flying"], 10, 2, [First, Third]);
        AssertPage(snapshot, ["unknown"], 10, 0, []);
    }

    [Fact]
    public void SeveralKeysUnionInBrowseOrderAndTheLimitCutsOnlyThePage()
    {
        var snapshot = Create(Older, Today);

        AssertPage(snapshot, ["trample", "flying"], 2, 3, [First, Second]);
        AssertPage(snapshot, ["flying", "trample", "unknown"], 12, 3, [First, Second, Third]);
    }

    [Fact]
    public void ItFitsOnlyItsOwnDateAndAnImportNoNewerThanItsOwn()
    {
        var snapshot = Create(Newer, Today);

        Assert.True(snapshot.Fits(Newer, Today));
        Assert.True(snapshot.Fits(Older, Today));
        Assert.True(snapshot.Fits(null, Today));
        Assert.False(snapshot.Fits(Newer, Today.AddDays(1)));
        Assert.False(snapshot.Fits(Newer, Today.AddDays(-1)));
        Assert.False(Create(Older, Today).Fits(Newer, Today));
        Assert.False(Create(null, Today).Fits(Older, Today));
        Assert.True(Create(null, Today).Fits(null, Today));
    }

    [Fact]
    public void ANewerImportOrALaterDateReplacesAndNothingGoesBackwards()
    {
        var held = Create(Older, Today);

        Assert.True(held.Replaces(null));
        Assert.True(Create(Newer, Today.AddDays(-1)).Replaces(held));
        Assert.True(Create(Older, Today).Replaces(held));
        Assert.True(Create(Older, Today.AddDays(1)).Replaces(held));
        Assert.False(Create(Older, Today.AddDays(-1)).Replaces(held));
        Assert.False(Create(null, Today.AddDays(1)).Replaces(held));
        Assert.False(held.Replaces(Create(Newer, Today)));
    }

    private static CatalogKeywordBrowseIndex.Snapshot Create(RulesSupportImport? import, DateOnly date)
    {
        return CatalogKeywordBrowseIndex.Snapshot.Create(
            import,
            date,
            [
                new CatalogKeywordBrowseIndex.Row(First, ["Flying", "flying", null]),
                new CatalogKeywordBrowseIndex.Row(Second, ["Trample"]),
                new CatalogKeywordBrowseIndex.Row(Third, ["FLYING", "Trample"]),
            ]);
    }

    private static void AssertPage(CatalogKeywordBrowseIndex.Snapshot snapshot, string[] keys, int limit, long total, Guid[] ids)
    {
        var page = snapshot.Page(keys, limit);
        Assert.Equal(total, page.Total);
        Assert.Equal(ids, page.Ids);
    }
}
