using Grimoire.Server.Features.Collection.Internal.Backup;
using static Grimoire.Server.IntegrationTests.Collection.Backup.CollectionBackupTestFiles;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// <c>CollectionBackupAccount</c>: the account marker (RFC 9562 UUID version 5 of
/// <c>users.id</c>) against the vectors in the <c>cases.json</c> header, and the account match
/// of a read header against the importing owner.
/// </summary>
public sealed class CollectionBackupAccountTests
{
    private static Guid Owner => Guid.Parse(CollectionBackupContractFixtures.CasesJson.GetProperty("owner").GetString()!);

    private static Guid OtherOwner => Guid.Parse(CollectionBackupContractFixtures.CasesJson.GetProperty("otherOwner").GetString()!);

    [Fact]
    public void TheMarkersAreTheVectorsOfTheCasesHeader()
    {
        var (owner, otherOwner) = CollectionBackupContractFixtures.AccountMarkers;

        Assert.Equal(owner, CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(Owner)));
        Assert.Equal(otherOwner, CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(OtherOwner)));
    }

    [Fact]
    public void AMarkerIsVersion5WithTheRfcVariantAndLowercaseText()
    {
        foreach (var owner in new[] { Owner, OtherOwner, Guid.Parse("abcdef01-2345-4678-9abc-def012345678") })
        {
            var text = CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(owner));
            Assert.Equal(text.ToLowerInvariant(), text);
            Assert.Equal('5', text[14]);
            Assert.Contains(text[19], "89ab");
        }
    }

    [Fact]
    public void TheNamespaceIsTheDesigns() =>
        Assert.Equal(Guid.Parse("b18ae0b3-dc1e-415b-9b80-6c821e63f661"), CollectionBackupAccount.NamespaceId);

    [Fact]
    public void TheOwnersMarkerIsSameInEitherCase()
    {
        var marker = CollectionBackupContractFixtures.AccountMarkers.Owner;

        Assert.Equal(CollectionBackupAccountMatch.Same, Match(Quoted(marker)));
        Assert.Equal(CollectionBackupAccountMatch.Same, Match(Quoted(marker.ToUpperInvariant())));
    }

    [Fact]
    public void AnyOtherMarkerIsOther()
    {
        Assert.Equal(CollectionBackupAccountMatch.Other, Match(Quoted(CollectionBackupContractFixtures.AccountMarkers.OtherOwner)));
        Assert.Equal(CollectionBackupAccountMatch.Other, Match(Quoted(Owner.ToString())));
    }

    [Fact]
    public void AnAbsentOrNullAccountIsNone()
    {
        Assert.Equal(CollectionBackupAccountMatch.None, CollectionBackupAccount.Match(CollectionBackupReader.Read(File(Copy())).Header, Owner));
        Assert.Equal(CollectionBackupAccountMatch.None, Match("null"));
    }

    [Theory]
    [InlineData("\"34c20e5a\"", "1")]
    [InlineData("\"00000000-0000-0000-0000-000000000000\"", "1")]
    [InlineData("1", "1")]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b308\"", "2")]
    [InlineData("null", "2")]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b308\"", "1.0")]
    [InlineData("\"34c20e5a-40f3-57e0-a0e4-35661196b308\"", "\"1\"")]
    public void AnInvalidAccountOrAVersionOtherThan1HasNoMatch(string account, string version) =>
        Assert.Null(Match(account, version));

    [Fact]
    public void NoHeaderHasNoMatch()
    {
        Assert.Null(CollectionBackupAccount.Match(null, Owner));
        Assert.Null(CollectionBackupAccount.Match(
            CollectionBackupReader.Read(CollectionBackupContractFixtures.Bytes("invalid/unsupported-format-other.grimoirebackup")).Header,
            Owner));
    }

    private static CollectionBackupAccountMatch? Match(string accountRaw, string version = "1") =>
        CollectionBackupAccount.Match(CollectionBackupReader.Read(FileWithAccount(accountRaw, version, Copy())).Header, Owner);
}
