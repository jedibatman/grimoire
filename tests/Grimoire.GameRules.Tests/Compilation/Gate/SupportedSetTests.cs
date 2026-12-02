namespace Grimoire.GameRules.Tests.Compilation.Gate;

public sealed class SupportedSetTests
{
    [Fact]
    public void ThePinnedSetHoldsTheSupportedCardsAtItsCommitInOrdinalOrder()
    {
        var ids = SupportedSet.OracleIds;

        Assert.Equal(SupportedSet.Count, ids.Length);
        Assert.Equal(SupportedSet.Sha256, SupportedSet.FileSha256);
        Assert.Equal(ids.Order(StringComparer.Ordinal), ids);
        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
    }
}
