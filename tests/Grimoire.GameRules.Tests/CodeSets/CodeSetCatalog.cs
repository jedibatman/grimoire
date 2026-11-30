using System.Collections.Immutable;
using System.Reflection;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Scenarios;

namespace Grimoire.GameRules.Tests.CodeSets;

/// <summary>
/// One closed code set: the static class that publishes it, its <c>All</c> set, its constants by
/// name, and the library file that declares it, relative to the library directory.
/// </summary>
internal sealed record CodeSet(Type Holder, ImmutableSortedSet<string> All, string SourceFile)
{
    public string Name => Holder.Name;

    /// <summary>The value of every public constant the holder declares, keyed by constant name.</summary>
    public ImmutableSortedDictionary<string, string> Constants { get; } = SortedKeyed.From(
        Holder.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(static field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(static field => KeyValuePair.Create(field.Name, (string)field.GetRawConstantValue()!)));
}

/// <summary>The seven closed sets the code-set checks cover.</summary>
internal static class CodeSetCatalog
{
    public static CodeSet RulesErrors { get; } = new(typeof(RulesErrorCodes), RulesErrorCodes.All, "Engine/RulesErrorCodes.cs");

    public static CodeSet SchemaErrors { get; } =
        new(typeof(CapabilitySchemaErrorCodes), CapabilitySchemaErrorCodes.All, "Capabilities/CapabilitySchemaErrorCodes.cs");

    public static CodeSet DeferredReasons { get; } = new(typeof(DeferredEffectReasons), DeferredEffectReasons.All, "Engine/DeferredEffectReasons.cs");

    public static CodeSet UnsupportedReasons { get; } =
        new(typeof(CapabilityUnsupportedReasons), CapabilityUnsupportedReasons.All, "Capabilities/CapabilityUnsupportedReasons.cs");

    public static CodeSet ScenarioErrors { get; } = new(typeof(ScenarioErrorCodes), ScenarioErrorCodes.All, "Scenarios/ScenarioError.cs");

    public static CodeSet CompilationReasonCodes { get; } =
        new(typeof(CompilationReasons), CompilationReasons.All, "Compilation/CompilationReasons.cs");

    public static CodeSet SupportTierReasonCodes { get; } =
        new(typeof(SupportTierReasons), SupportTierReasons.All, "Compilation/SupportTierReasons.cs");

    public static ImmutableArray<CodeSet> All { get; } =
        [RulesErrors, SchemaErrors, DeferredReasons, UnsupportedReasons, ScenarioErrors, CompilationReasonCodes, SupportTierReasonCodes];

    /// <summary>
    /// Codes that nothing in the library produces any more, so no test can. Each entry names its
    /// set and constant; the closure tests require every entry to stay exactly that (still in its
    /// set, still unreferenced), so the list empties when the codes are removed.
    /// </summary>
    public static ImmutableArray<(CodeSet Set, string Constant)> KnownUnproduced { get; } =
    [
        // compile-cards-from-oracle-text stages its two sets: each slice removes the entries it produces.
        // Slice B (matcher and round trip).
        (CompilationReasonCodes, nameof(CompilationReasons.UnmappedSpan)),
        (CompilationReasonCodes, nameof(CompilationReasons.AmbiguousProduction)),
        (CompilationReasonCodes, nameof(CompilationReasons.NotLowerable)),
        (CompilationReasonCodes, nameof(CompilationReasons.RoundTripMismatch)),

        // Slice C (characteristics, lowering, and outcomes).
        (CompilationReasonCodes, nameof(CompilationReasons.UnsupportedLayout)),
        (CompilationReasonCodes, nameof(CompilationReasons.CatalogFactsInsufficient)),
        (CompilationReasonCodes, nameof(CompilationReasons.CharacteristicNotModeled)),
        (CompilationReasonCodes, nameof(CompilationReasons.KeywordFactsMismatch)),
        (CompilationReasonCodes, nameof(CompilationReasons.LoweringRejected)),

        // Slice D (support tiers).
        (SupportTierReasonCodes, nameof(SupportTierReasons.NotComplete)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.TemplateUntested)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioCostUnpayable)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioActionUnavailable)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioRulesError)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioEffectDeferred)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioProbeUnobserved)),
        (SupportTierReasonCodes, nameof(SupportTierReasons.ScenarioNondeterministic)),
    ];

    public static bool IsKnownUnproduced(CodeSet set, string constant) =>
        KnownUnproduced.Any(entry => entry.Set == set && entry.Constant == constant);
}
