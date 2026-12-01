using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>
/// The closed set of tier reasons: why a compiled card's support tier is <c>not_supported</c>, and
/// <c>verified_pin_mismatch</c>, the one reason a <c>covered</c> card can carry.
/// </summary>
internal static class SupportTierReasons
{
    /// <summary>The card's compilation outcome is not Complete.</summary>
    public const string NotComplete = "not_complete";

    /// <summary>A production or characteristic rule the card uses lacks a passing golden or engine template case.</summary>
    public const string TemplateUntested = "template_untested";

    /// <summary>The generated scenario cannot pay a symbol of the card's cost.</summary>
    public const string ScenarioCostUnpayable = "scenario_cost_unpayable";

    /// <summary>No published legal action casts or plays the card once its cost is in the pool.</summary>
    public const string ScenarioActionUnavailable = "scenario_action_unavailable";

    /// <summary>The generated scenario reached a rules error.</summary>
    public const string ScenarioRulesError = "scenario_rules_error";

    /// <summary>The generated scenario recorded a deferred effect.</summary>
    public const string ScenarioEffectDeferred = "scenario_effect_deferred";

    /// <summary>A probe of a lowered record did not observe its effect.</summary>
    public const string ScenarioProbeUnobserved = "scenario_probe_unobserved";

    /// <summary>Two runs of the generated scenario reached different state hashes.</summary>
    public const string ScenarioNondeterministic = "scenario_nondeterministic";

    /// <summary>
    /// An event the card caused through an effect record has a type that kind's signature does not
    /// emit, or a record whose signature emits something caused none of it.
    /// </summary>
    public const string ScenarioSignatureMismatch = "scenario_signature_mismatch";

    /// <summary>A covered card's registered Verified case pins text, tree, or records digests that differ from the live compile.</summary>
    public const string VerifiedPinMismatch = "verified_pin_mismatch";

    /// <summary>Every reason in the set.</summary>
    public static ImmutableSortedSet<string> All { get; } = SortedKeyed.SetFrom(
    [
        NotComplete,
        TemplateUntested,
        ScenarioCostUnpayable,
        ScenarioActionUnavailable,
        ScenarioRulesError,
        ScenarioEffectDeferred,
        ScenarioProbeUnobserved,
        ScenarioNondeterministic,
        ScenarioSignatureMismatch,
        VerifiedPinMismatch,
    ]);
}
