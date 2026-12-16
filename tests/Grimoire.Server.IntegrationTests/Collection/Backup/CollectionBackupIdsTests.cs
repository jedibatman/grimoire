using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;
using Grimoire.Server.Features.Collection.Internal.Backup;

namespace Grimoire.Server.IntegrationTests.Collection.Backup;

/// <summary>
/// <c>CollectionBackupIds</c>: the RFC 9562 UUID version 5 derived id and its nine-id chain,
/// against the design's test vector and the vectors recorded in <c>cases.json</c> for Swift.
/// </summary>
public sealed class CollectionBackupIdsTests
{
    private static readonly Guid Owner = Guid.Parse("00000000-0000-4000-8000-0000000000a1");

    private static readonly Guid RowId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    [Fact]
    public void TheDesignsTestVectorDerives() =>
        Assert.Equal("50e1f4f7-8b08-5442-86a5-dcf9b8917fcc", CollectionBackupFormat.IdText(CollectionBackupIds.Derive(Owner, RowId)));

    [Fact]
    public void TheChainIsTheVectorsRecordedInTheCasesHeader()
    {
        var header = CollectionBackupContractFixtures.CasesJson;
        var owner = Guid.Parse(header.GetProperty("owner").GetString()!);
        var chain = header.GetProperty("derivedChain");
        var rowId = Guid.Parse(chain.GetProperty("rowId").GetString()!);
        var recorded = chain.GetProperty("ids").EnumerateArray().Select(static id => id.GetString()!).ToList();

        Assert.Equal(recorded, CollectionBackupIds.DeriveChain(owner, rowId).Select(CollectionBackupFormat.IdText));
    }

    [Fact]
    public void TheChainIsTheDerivedIdThenTheEightNumberedNames()
    {
        var chain = CollectionBackupIds.DeriveChain(Owner, RowId);

        Assert.Equal(9, chain.Count);
        Assert.Equal(CollectionBackupIds.Derive(Owner, RowId), chain[0]);
        for (var n = 1; n <= 8; n++)
        {
            Assert.Equal(Reference($"00000000-0000-4000-8000-0000000000a1/11111111-1111-4111-8111-111111111111/{n}"), chain[n]);
        }

        Assert.Equal(9, chain.Distinct().Count());
    }

    [Fact]
    public void TheNameIsLowercaseHyphenatedWhateverTheInput()
    {
        var upperOwner = Guid.Parse("00000000-0000-4000-8000-0000000000A1");

        Assert.Equal(Reference("00000000-0000-4000-8000-0000000000a1/11111111-1111-4111-8111-111111111111"), CollectionBackupIds.Derive(upperOwner, RowId));
    }

    [Fact]
    public void EveryDerivedIdIsVersion5WithTheRfcVariantAndLowercaseText()
    {
        foreach (var id in CollectionBackupIds.DeriveChain(Owner, Guid.Parse("abcdef01-2345-4678-9abc-def012345678")))
        {
            var text = CollectionBackupFormat.IdText(id);
            Assert.Equal(text.ToLowerInvariant(), text);
            Assert.Equal('5', text[14]);
            Assert.Contains(text[19], "89ab");
        }
    }

    [Fact]
    public void DerivationIsPerOwner() =>
        Assert.NotEqual(
            CollectionBackupIds.Derive(Owner, RowId),
            CollectionBackupIds.Derive(Guid.Parse("00000000-0000-4000-8000-0000000000b2"), RowId));

    // An independent RFC 9562 section 5.5 computation: SHA-1 over the namespace's 16 bytes in
    // network order and the name's UTF-8 bytes, the first 16 bytes with version and variant set.
    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "UUID version 5 is defined over SHA-1; the id is a name, not a secret or a signature.")]
    private static Guid Reference(string name)
    {
        var space = Convert.FromHexString("7960c602fd6f4abfb58b19c373d9f467");
        var hash = SHA1.HashData([.. space, .. Encoding.UTF8.GetBytes(name)]);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return Guid.Parse(Convert.ToHexStringLower(hash.AsSpan(0, 16)));
    }
}
