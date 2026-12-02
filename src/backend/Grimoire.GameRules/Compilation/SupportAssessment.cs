using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Compilation;

/// <summary>How a card's live compile stands against a support manifest (design Decision 9).</summary>
public enum SupportAssessmentState
{
    /// <summary>The caller holds no readable manifest of the current format and versions; written <c>unavailable</c>.</summary>
    Unavailable,

    /// <summary>No row names the card's Oracle ID; written <c>not_assessed</c>.</summary>
    NotAssessed,

    /// <summary>The live compile differs from the row in its faces, outcome, or records; written <c>stale</c>.</summary>
    Stale,

    /// <summary>The live compile agrees with the row, whose tier and tier reasons apply; written <c>current</c>.</summary>
    Current,
}

/// <summary>
/// One card's assessment against a support manifest: its state, the card's row when the manifest
/// has one, and the live compile's capability, which is null unless the card compiles Complete.
/// </summary>
public sealed record SupportAssessment
{
    internal SupportAssessment(SupportAssessmentState state, SupportManifestRow? row, CardCapability? capability)
    {
        State = state;
        Row = row;
        Capability = capability;
    }

    public SupportAssessmentState State { get; }

    /// <summary>The card's row, when the manifest has one.</summary>
    public SupportManifestRow? Row { get; }

    /// <summary>The live compile's lowered capability, or null unless the card compiles Complete.</summary>
    public CardCapability? Capability { get; }

    /// <summary>The row's tier when the assessment is current, and null otherwise.</summary>
    public string? Tier => State == SupportAssessmentState.Current ? Row?.Tier : null;

    /// <summary>The row's tier reasons when the assessment is current, and empty otherwise.</summary>
    public ImmutableArray<SupportTierReason> TierReasons => State == SupportAssessmentState.Current && Row is { } row ? row.TierReasons : [];
}
