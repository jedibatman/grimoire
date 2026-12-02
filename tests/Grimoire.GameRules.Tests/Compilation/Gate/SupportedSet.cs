using System.Collections.Immutable;
using System.Security.Cryptography;
using Grimoire.GameRules.Tests.Architecture;

namespace Grimoire.GameRules.Tests.Compilation.Gate;

/// <summary>
/// The pinned set of design Decision 1: the Oracle IDs of the cards supported at <c>0bfcef33</c>, the
/// committed manifest's rows whose comparison was <c>same</c> or <c>provider_only</c>, sorted
/// ordinally, one per line. It is never recomputed from the live providers.
/// </summary>
internal static class SupportedSet
{
    public const int Count = 704;
    public const string Sha256 = "90e3c1cf68c7f623f91ec819b8b6d9bc6a828fc24cff561b5536f00859381ebc";

    public static string FilePath => Path.Combine(RepositoryPaths.TestDirectory, "Compilation", "Gate", "supported-at-0bfcef33.txt");

    public static ImmutableArray<string> OracleIds => [.. File.ReadAllText(FilePath).Split('\n').Where(static line => line.Length > 0)];

    public static string FileSha256 => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(FilePath)));
}
