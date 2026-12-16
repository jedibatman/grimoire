using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// The per-owner derived copy ids (design, Copy Id Across Owners): the RFC 9562 UUID version 5
/// in the design's namespace named <c>&lt;owner id&gt;/&lt;row id&gt;</c>, and the derived
/// chain, that id followed by the ids named <c>&lt;owner id&gt;/&lt;row id&gt;/&lt;n&gt;</c> for
/// <c>n</c> from 1 to 8. Both ids in a name are lowercase hyphenated.
/// </summary>
internal static class CollectionBackupIds
{
    /// <summary>The UUID version 5 namespace of derived copy ids.</summary>
    public static readonly Guid NamespaceId = new("7960c602-fd6f-4abf-b58b-19c373d9f467");

    /// <summary>The ids in a derived chain: the derived id and eight numbered ids.</summary>
    public const int ChainLength = 9;

    /// <summary>The derived id of <paramref name="copyId"/> for <paramref name="ownerId"/>.</summary>
    public static Guid Derive(Guid ownerId, Guid copyId) => Version5(Name(ownerId, copyId));

    /// <summary>The derived chain of <paramref name="copyId"/> for <paramref name="ownerId"/>, in lookup order.</summary>
    public static IReadOnlyList<Guid> DeriveChain(Guid ownerId, Guid copyId)
    {
        var name = Name(ownerId, copyId);
        var chain = new Guid[ChainLength];
        chain[0] = Version5(name);
        for (var n = 1; n < ChainLength; n++)
        {
            chain[n] = Version5(string.Create(CultureInfo.InvariantCulture, $"{name}/{n}"));
        }

        return chain;
    }

    private static string Name(Guid ownerId, Guid copyId) =>
        $"{CollectionBackupFormat.IdText(ownerId)}/{CollectionBackupFormat.IdText(copyId)}";

    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "UUID version 5 (RFC 9562) is defined over SHA-1; a derived id is a name, not a secret or a signature.")]
    private static Guid Version5(string name)
    {
        Span<byte> input = stackalloc byte[16 + Encoding.UTF8.GetMaxByteCount(name.Length)];
        NamespaceId.TryWriteBytes(input, bigEndian: true, out _);
        var length = 16 + Encoding.UTF8.GetBytes(name, input[16..]);

        Span<byte> hash = stackalloc byte[SHA1.HashSizeInBytes];
        SHA1.HashData(input[..length], hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }
}
