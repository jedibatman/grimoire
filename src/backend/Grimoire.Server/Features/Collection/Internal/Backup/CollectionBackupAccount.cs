using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>How a file's <c>account</c> compares with the importing owner (design, Account Marker).</summary>
internal enum CollectionBackupAccountMatch
{
    /// <summary>The file's marker is the owner's: the file's ids are used.</summary>
    Same,

    /// <summary>The file names no account (absent or null): the file's ids are used.</summary>
    None,

    /// <summary>The file names another account: its ids are neither looked up nor written.</summary>
    Other
}

/// <summary>
/// The request's <c>noAccountIds</c> (design, No-Account Choice): whether a file that names no
/// account uses its ids, or has every copy added as new, as another account's file would.
/// </summary>
internal enum CollectionBackupNoAccountIds
{
    /// <summary>The file's ids are used (the default).</summary>
    Use,

    /// <summary>A <c>none</c> file is planned and written as an <c>other</c> file.</summary>
    New
}

/// <summary>
/// The account marker (design, Account Marker): the RFC 9562 UUID version 5 in the design's
/// namespace named by the UTF-8 lowercase hyphenated text of the account's <c>users.id</c>, and
/// the account match of a read header against the importing owner.
/// </summary>
internal static class CollectionBackupAccount
{
    /// <summary>The UUID version 5 namespace of account markers.</summary>
    public static readonly Guid NamespaceId = new("b18ae0b3-dc1e-415b-9b80-6c821e63f661");

    /// <summary>The account marker of the account whose <c>users.id</c> is <paramref name="ownerId"/>.</summary>
    public static Guid Marker(Guid ownerId) => Version5(CollectionBackupFormat.IdText(ownerId));

    /// <summary>
    /// The account match of <paramref name="header"/> for <paramref name="ownerId"/>; null when
    /// the header was not read, its <c>version</c> is not 1, or its <c>account</c> is invalid.
    /// </summary>
    public static CollectionBackupAccountMatch? Match(CollectionBackupHeader? header, Guid ownerId)
    {
        if (header is null || CollectionBackupReader.VersionIssue(header.Version) is not null || header.AccountInvalid)
        {
            return null;
        }

        if (header.Account is not { } account)
        {
            return CollectionBackupAccountMatch.None;
        }

        return account == Marker(ownerId) ? CollectionBackupAccountMatch.Same : CollectionBackupAccountMatch.Other;
    }

    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "UUID version 5 (RFC 9562) is defined over SHA-1; the marker is a name, not a secret or a signature.")]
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
