namespace Grimoire.GameRules.Compilation;

/// <summary>
/// The versions of the Oracle-text compiler this library holds. A support manifest built by another
/// parser version or grammar digest is unavailable to this library (design Decision 9).
/// </summary>
public static class OracleCompilation
{
    /// <summary>The parser version, such as <c>oracle-parser-2</c>.</summary>
    public const string ParserVersion = OracleGrammar.ParserVersion;

    /// <summary>The grammar digest: the canonical hash of the grammar's descriptors under the caller tag <c>oracle-grammar</c>.</summary>
    public static string GrammarDigest { get; } = OracleGrammar.Starter.Digest;
}
