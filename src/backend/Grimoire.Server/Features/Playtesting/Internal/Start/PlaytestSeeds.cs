using System.Buffers.Text;
using System.Security.Cryptography;

namespace Grimoire.Server.Features.Playtesting.Internal.Start;

/// <summary>
/// The game seed of a readiness preview or a start: 128 bits from a cryptographic random
/// source, as 22 unpadded base64url characters. No request field chooses it, because the state
/// hash is public and a guessable seed would reveal every shuffle and tie-break.
/// </summary>
internal static class PlaytestSeeds
{
    /// <summary>The number of random bytes in a seed.</summary>
    public const int ByteLength = 16;

    /// <summary>A new seed.</summary>
    public static string Generate()
    {
        Span<byte> bytes = stackalloc byte[ByteLength];
        RandomNumberGenerator.Fill(bytes);
        return Base64Url.EncodeToString(bytes);
    }
}
