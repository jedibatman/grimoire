using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Compilation;

/// <summary>What a card's generated smoke scenario reached (design Decision 10). Only <see cref="SupportTiers"/> maps it to a code.</summary>
internal enum GeneratedScenarioResult
{
    Passed,
    CostUnpayable,
    ActionUnavailable,
    RulesError,
    EffectDeferred,
    ProbeUnobserved,
    Nondeterministic,
    SignatureMismatch,
}

/// <summary>
/// What a card's registered Verified case reached (design Decision 7): it passed with matching pins,
/// its behavior failed, or its pins differ from the live compile.
/// </summary>
internal enum VerifiedCaseResult
{
    Passed,
    Failed,
    PinMismatch,
}

/// <summary>One tier reason: its code from <see cref="SupportTierReasons"/> and, for <c>template_untested</c>, the production or rule it names.</summary>
public sealed record SupportTierReason(string Code, string? Detail) : ICanonicalRecord
{
    void ICanonicalRecord.WriteCanonical(CanonicalWriter writer) => writer.BeginObject()
        .Field("code", Code)
        .Field("detail", Detail)
        .EndObject();
}

/// <summary>A card's support tier and, when it is not covered, its tier reasons ordered by code and then detail.</summary>
internal sealed record SupportTier(string Tier, ImmutableArray<SupportTierReason> Reasons);

/// <summary>
/// The support tier of a compiled card, from evidence alone (design Decision 8). The manifest builder
/// records it; <c>CapabilityBundle.Decide</c> grants a card only through its manifest row's tier.
/// </summary>
internal static class SupportTiers
{
    public const string Covered = "covered";
    public const string NotSupported = "not_supported";
    public const string Verified = "verified";

    /// <summary>
    /// A card is <c>covered</c> when it is Complete, none of the productions and characteristic rules
    /// it uses is in <paramref name="untestedTemplates"/> (those lacking a passing golden or engine
    /// template case), and its generated scenario passed. A card that is not Complete has no scenario
    /// and gets <c>not_complete</c> alone. Each untested template the card uses gets its own
    /// <c>template_untested</c> reason naming it.
    /// </summary>
    public static SupportTier Evaluate(CompiledCard card, ImmutableArray<string> untestedTemplates, GeneratedScenarioResult? scenario) =>
        Evaluate(card, untestedTemplates, scenario, null);

    /// <summary>
    /// <see cref="Evaluate(CompiledCard, ImmutableArray{string}, GeneratedScenarioResult?)"/>, with the
    /// card's Verified case, if one is registered. A covered card is <c>verified</c> when its case
    /// passed with matching pins, and stays <c>covered</c> with <c>verified_pin_mismatch</c>, the one
    /// reason a covered card can carry, when its pins differ; a failing case leaves it covered, and its
    /// test fails. A card that is not covered is unaffected.
    /// </summary>
    public static SupportTier Evaluate(CompiledCard card, ImmutableArray<string> untestedTemplates, GeneratedScenarioResult? scenario, VerifiedCaseResult? verified)
    {
        var tier = Evaluate(card, untestedTemplates, scenario, out var covered);
        return (covered, verified) switch
        {
            (true, VerifiedCaseResult.Passed) => new SupportTier(Verified, []),
            (true, VerifiedCaseResult.PinMismatch) => new SupportTier(Covered, ImmutableArray.Create(new SupportTierReason(SupportTierReasons.VerifiedPinMismatch, null))),
            _ => tier,
        };
    }

    private static SupportTier Evaluate(CompiledCard card, ImmutableArray<string> untestedTemplates, GeneratedScenarioResult? scenario, out bool covered)
    {
        covered = false;
        ArgumentNullException.ThrowIfNull(card);
        if (card.Outcome != CompilationOutcome.Complete)
        {
            return new SupportTier(NotSupported, ImmutableArray.Create(new SupportTierReason(SupportTierReasons.NotComplete, null)));
        }

        if (scenario is null)
        {
            throw new ArgumentNullException(nameof(scenario), "A Complete card needs its generated scenario result.");
        }

        var untested = untestedTemplates.IsDefault ? [] : untestedTemplates;
        var reasons = ImmutableArray.CreateBuilder<SupportTierReason>();
        foreach (var template in UsedTemplates(card).Where(template => untested.Contains(template, StringComparer.Ordinal)))
        {
            reasons.Add(new SupportTierReason(SupportTierReasons.TemplateUntested, template));
        }

        if (ScenarioReason(scenario.Value) is { } reason)
        {
            reasons.Add(new SupportTierReason(reason, null));
        }

        covered = reasons.Count == 0;
        return covered
            ? new SupportTier(Covered, [])
            : new SupportTier(
                NotSupported,
                [.. reasons.OrderBy(static reason => reason.Code, StringComparer.Ordinal).ThenBy(static reason => reason.Detail ?? "", StringComparer.Ordinal)]);
    }

    /// <summary>The productions and characteristic rules a card's compilation uses: its nodes' rules and its applied rules.</summary>
    public static ImmutableArray<string> UsedTemplates(CompiledCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return
        [
            .. card.Faces.SelectMany(static face => face.Nodes).Select(static node => node.Rule)
                .Concat(card.Rules.Select(static rule => rule.Rule))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string? ScenarioReason(GeneratedScenarioResult scenario) => scenario switch
    {
        GeneratedScenarioResult.Passed => null,
        GeneratedScenarioResult.CostUnpayable => SupportTierReasons.ScenarioCostUnpayable,
        GeneratedScenarioResult.ActionUnavailable => SupportTierReasons.ScenarioActionUnavailable,
        GeneratedScenarioResult.RulesError => SupportTierReasons.ScenarioRulesError,
        GeneratedScenarioResult.EffectDeferred => SupportTierReasons.ScenarioEffectDeferred,
        GeneratedScenarioResult.ProbeUnobserved => SupportTierReasons.ScenarioProbeUnobserved,
        GeneratedScenarioResult.Nondeterministic => SupportTierReasons.ScenarioNondeterministic,
        GeneratedScenarioResult.SignatureMismatch => SupportTierReasons.ScenarioSignatureMismatch,
        _ => throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null),
    };
}
