using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// Builds manifest rows that agree with a card's live compile, for tests that use synthetic cards
/// with <see cref="SupportManifest.FromRows"/>. Server code reads the committed manifest instead, and
/// an architecture test keeps it from referencing this type.
/// </summary>
public static class SupportManifestRows
{
    /// <summary>
    /// The row the manifest builder would write for <paramref name="facts"/> with
    /// <paramref name="tier"/> and no tier reasons: the card's input digest, records digest, outcome,
    /// and each stored face's text and tree digests.
    /// </summary>
    /// <exception cref="ArgumentException">The tier is unknown, or is <c>covered</c> or <c>verified</c> for a card that is not Complete.</exception>
    public static SupportManifestRow FromCompilation(CatalogCardFacts facts, string tier)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(tier);
        var compiled = OracleCompiler.Compile(facts);
        var stored = OracleCompiler.StoredFaces(facts);
        var row = new SupportManifestRow
        {
            OracleId = facts.OracleCardId,
            Name = facts.Name,
            InputDigest = OracleCompilationInput.Of(facts).Digest,
            RecordsDigest = compiled.RecordsDigest,
            Outcome = OracleCompiler.NameOf(compiled.Outcome),
            Tier = tier,
            TierReasons = [],
            Faces =
            [
                .. stored.Select((face, index) => new SupportManifestFace
                {
                    Index = index,
                    TextDigest = OracleCompiler.TextDigest(face.Text),
                    TreeDigest = index < compiled.Faces.Length ? compiled.Faces[index].TreeDigest : null,
                }),
            ],
        };

        return SupportManifest.RowProblem(row) is { } problem
            ? throw new ArgumentException("The row for " + facts.OracleCardId + " is not well formed: " + problem + ".", nameof(tier))
            : row;
    }
}
