using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>A code and its label.</summary>
internal sealed record RulesSupportCode(string Code, string Label);

/// <summary>A tier reason as the card support read shows it.</summary>
internal sealed record RulesSupportTierReason(string Code, string Label, string? Detail);

/// <summary>
/// A face reason as the card support read shows it: the manifest's fields, their labels, and,
/// for a span reason, the excerpt of the stored text the span covers, or null when the span falls
/// outside that text.
/// </summary>
internal sealed record RulesSupportFaceReason(
    string Code,
    string Label,
    string? Capability,
    string? CapabilityLabel,
    string? Detail,
    int? Start,
    int? End,
    string? Excerpt);

/// <summary>One face of a current card and the reasons the manifest records on it, in file order.</summary>
internal sealed record RulesSupportFace(int Index, string? Name, ImmutableArray<RulesSupportFaceReason> Reasons);

/// <summary>
/// One card's rules support (design Decision 2): its effective tier and assessment, and, only for
/// a current card, its outcome, tier reasons, and per-face reasons; its catalog blocker and
/// blockers only when it is current and not granted.
/// </summary>
internal sealed record CardRulesSupport
{
    public required string OracleCardId { get; init; }

    public required string Name { get; init; }

    public required string Tier { get; init; }

    public required string Assessment { get; init; }

    public string? NotAssessedReason { get; init; }

    public string? Outcome { get; init; }

    public RulesSupportCode? CatalogBlocker { get; init; }

    public ImmutableArray<RulesSupportTierReason> TierReasons { get; init; } = [];

    public ImmutableArray<RulesSupportBlocker> Blockers { get; init; } = [];

    public ImmutableArray<RulesSupportFace> Faces { get; init; } = [];

    /// <summary>
    /// The card's support from its decision. <paramref name="facts"/> are the facts the decision
    /// was made from; <paramref name="storedCommanderLegality"/> is the stored value even when
    /// those facts' legalities are withheld.
    /// </summary>
    public static CardRulesSupport From(
        CatalogCardFacts facts,
        CardSupportDecision decision,
        string? storedCommanderLegality,
        CapabilityTaxonomy taxonomy)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentNullException.ThrowIfNull(taxonomy);

        var assessment = decision.Assessment;
        var state = RulesSupportAssessments.ToToken(assessment.State)
            ?? throw new InvalidOperationException("A card cannot be read against an unavailable support manifest.");
        var support = new CardRulesSupport
        {
            OracleCardId = facts.OracleCardId,
            Name = facts.Name,
            Tier = decision.Granted ? assessment.Tier! : RulesSupportTiers.NotSupported,
            Assessment = state,
            NotAssessedReason = assessment.State == SupportAssessmentState.NotAssessed
                ? RulesSupportNotAssessedReasons.For(storedCommanderLegality)
                : null,
        };
        if (assessment.State != SupportAssessmentState.Current || assessment.Row is not { } row)
        {
            return support;
        }

        return support with
        {
            Outcome = row.Outcome,
            CatalogBlocker = decision.Granted || decision.CatalogBlocker is not { } catalogBlocker
                ? null
                : new RulesSupportCode(catalogBlocker, RulesSupportLabels.ForCode(catalogBlocker)),
            TierReasons =
            [
                .. assessment.TierReasons.Select(static reason =>
                    new RulesSupportTierReason(reason.Code, RulesSupportLabels.ForCode(reason.Code), reason.Detail)),
            ],
            Blockers = RulesSupportBlockers.Of(decision, taxonomy),
            Faces = [.. row.Faces.Select(face => Face(facts, face, taxonomy))],
        };
    }

    private static RulesSupportFace Face(CatalogCardFacts facts, SupportManifestFace face, CapabilityTaxonomy taxonomy)
    {
        var (name, text) = StoredFace(facts, face.Index);
        return new RulesSupportFace(
            face.Index,
            name,
            [
                .. face.Reasons.Select(reason => new RulesSupportFaceReason(
                    reason.Code,
                    RulesSupportLabels.ForCode(reason.Code),
                    reason.Capability,
                    reason.Capability is { } capability ? taxonomy.Find(capability)?.Name ?? capability : null,
                    reason.Detail,
                    reason.Start,
                    reason.End,
                    Excerpt(text, reason.Start, reason.End))),
            ]);
    }

    /// <summary>
    /// The name and stored text of the face at <paramref name="index"/>, by the rule the compiler
    /// reads: the stored card face's text when the card has faces, otherwise the card's own text
    /// as one face named for the card. A face never borrows the card-level text.
    /// </summary>
    internal static (string? Name, string? Text) StoredFace(CatalogCardFacts facts, int index)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (facts.CardFaces is { IsDefaultOrEmpty: false } faces)
        {
            return index >= 0 && index < faces.Length ? (faces[index].Name, faces[index].OracleText) : (null, null);
        }

        return index == 0 ? (facts.Name, facts.OracleText) : (null, null);
    }

    /// <summary>The UTF-16 substring <c>[start, end)</c> of <paramref name="text"/>, or null without a span or when it falls outside the text.</summary>
    internal static string? Excerpt(string? text, int? start, int? end) =>
        text is not null && start is { } from && end is { } to && from >= 0 && from <= to && to <= text.Length
            ? text[from..to]
            : null;
}
