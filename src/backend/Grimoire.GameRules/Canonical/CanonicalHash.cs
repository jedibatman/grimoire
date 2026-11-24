using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Grimoire.GameRules.Canonical;

/// <summary>
/// Hashes under <c>canonical-json-sha256-v1</c>: lowercase hex SHA-256 of the canonical array
/// <c>[tag, part, ...]</c>, whose first element is a domain tag. The library reserves the tags
/// <c>bundle</c>, <c>event</c>, <c>state</c>, <c>shuffle</c>, and <c>rank</c>.
/// </summary>
public static class CanonicalHash
{
    internal const string BundleTag = "bundle";
    internal const string EventTag = "event";
    internal const string StateTag = "state";
    internal const string ShuffleTag = "shuffle";
    internal const string RankTag = "rank";

    private const int DigestLength = 32;

    /// <summary>The library's own domain tags, which callers may not use.</summary>
    public static ImmutableSortedSet<string> ReservedTags =>
        SortedKeyed.SetFrom([BundleTag, EventTag, StateTag, ShuffleTag, RankTag]);

    /// <summary>The event chain before any event: 32 zero bytes, as hex.</summary>
    internal static string InitialChain => new('0', DigestLength * 2);

    /// <summary>Returns the lowercase hex hash of <c>[tag, part, ...]</c> under a caller domain tag.</summary>
    /// <exception cref="ArgumentException">The tag is empty or reserved, or a string is not valid UTF-16.</exception>
    public static string Compute(string tag, params RulesValue[] parts)
    {
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(parts);
        if (tag.Length == 0)
        {
            throw new ArgumentException("A domain tag must not be empty.", nameof(tag));
        }

        if (ReservedTags.Contains(tag))
        {
            throw new ArgumentException("The domain tag \"" + tag + "\" is reserved by the rules library.", nameof(tag));
        }

        return Hex(Digest(tag, writer => WriteParts(writer, parts)));
    }

    /// <summary>The SHA-256 digest of the canonical array <c>[tag, ...]</c>.</summary>
    internal static byte[] Digest(string tag, Action<CanonicalWriter> writeParts) =>
        SHA256.HashData(Tagged(new CanonicalWriter(), tag, writeParts).WrittenSpan);

    /// <summary>The hash of one record under a library tag: <c>[tag, record]</c>.</summary>
    internal static string OfRecord(string tag, ICanonicalRecord record) =>
        Hex(Digest(tag, writer => writer.WriteRecord(record)));

    /// <summary>
    /// The hash of one record under a library tag, or null when a string in the record is not
    /// valid UTF-16, so an entry point can return <c>invalid_trusted_input</c> instead of throwing.
    /// </summary>
    internal static string? TryOfRecord(string tag, ICanonicalRecord record)
    {
        var writer = Tagged(new CanonicalWriter(refuseInvalidText: false), tag, current => current.WriteRecord(record));
        return writer.HasInvalidText ? null : Hex(SHA256.HashData(writer.WrittenSpan));
    }

    private static CanonicalWriter Tagged(CanonicalWriter writer, string tag, Action<CanonicalWriter> writeParts)
    {
        writer.BeginArray();
        writer.WriteString(tag);
        writeParts(writer);
        writer.EndArray();
        return writer;
    }

    /// <summary>
    /// Extends the event chain: SHA-256 of the previous chain's raw 32 bytes followed by the new
    /// event hash's raw 32 bytes, returned as hex.
    /// </summary>
    /// <exception cref="ArgumentException">Either input is not 64 hex characters.</exception>
    internal static string ExtendChain(string chain, string eventHash)
    {
        Span<byte> input = stackalloc byte[DigestLength * 2];
        DecodeDigest(chain, input[..DigestLength], nameof(chain));
        DecodeDigest(eventHash, input[DigestLength..], nameof(eventHash));
        return Hex(SHA256.HashData(input));
    }

    internal static string Hex(ReadOnlySpan<byte> digest) => Convert.ToHexStringLower(digest);

    internal static void WriteParts(CanonicalWriter writer, IEnumerable<RulesValue> parts)
    {
        foreach (var part in parts)
        {
            if (part is null)
            {
                throw new ArgumentException("A hash part is null; use RulesValue.Null.", nameof(parts));
            }

            writer.WriteValue(part);
        }
    }

    private static void DecodeDigest(string hex, Span<byte> destination, string parameterName)
    {
        if (hex is null || hex.Length != DigestLength * 2 ||
            Convert.FromHexString(hex, destination, out _, out var written) != System.Buffers.OperationStatus.Done ||
            written != DigestLength)
        {
            throw new ArgumentException("A digest must be 64 hex characters.", parameterName);
        }
    }
}
