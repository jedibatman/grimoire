using Grimoire.GameRules.Compilation;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// One card's grant decision (design Decision 9), from <see cref="CapabilityBundle.Decide"/>: its
/// assessment, which carries the row's tier; the snapshot's catalog blocker, if any; whether it is
/// granted; the capability a bundle records for it; and, when it is not granted, its one reason.
/// </summary>
public sealed record CardSupportDecision
{
    internal CardSupportDecision(SupportAssessment assessment, string? catalogBlocker, CardCapability capability)
    {
        Assessment = assessment;
        CatalogBlocker = catalogBlocker;
        Capability = capability;
    }

    public SupportAssessment Assessment { get; }

    /// <summary><c>missing_type_line</c> or <c>basic_land_mana_unknown</c> when the card's snapshot has one, and null otherwise.</summary>
    public string? CatalogBlocker { get; }

    /// <summary>The granted capability, or the unsupported record carrying <see cref="UnsupportedReason"/>.</summary>
    public CardCapability Capability { get; }

    /// <summary>Whether the card is granted: supported and executable.</summary>
    public bool Granted => Capability.SupportStatus == SupportStatus.Supported;

    /// <summary>The one unsupported reason, or null when the card is granted.</summary>
    public string? UnsupportedReason => Granted ? null : Capability.UnsupportedReasons.Single();
}
