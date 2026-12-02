using System.Collections.Frozen;
using System.Collections.Immutable;
using Grimoire.GameRules.Capabilities;
using Grimoire.GameRules.Compilation;

namespace Grimoire.Server.Features.Catalog.Internal.RulesSupport;

/// <summary>The blocker kinds of design Decision 4; <see cref="Capability"/> ranks apart from the rest.</summary>
internal static class RulesSupportBlockerKinds
{
    public const string Capability = "capability";
    public const string Keyword = "keyword";
    public const string Production = "production";
    public const string Characteristic = "characteristic";
    public const string Catalog = "catalog";
    public const string Reason = "reason";

    public static FrozenSet<string> All { get; } =
        FrozenSet.Create(StringComparer.Ordinal, Capability, Keyword, Production, Characteristic, Catalog, Reason);
}

/// <summary>
/// One blocker: a kind and a code, keyed <c>kind:code</c>, with its label and, for a capability,
/// its rule numbers.
/// </summary>
internal sealed record RulesSupportBlocker(string Kind, string Code, string Label, ImmutableArray<string> Rules)
{
    public string Key => RulesSupportBlockers.Key(Kind, Code);

    /// <summary>True for the capability group; every other kind ranks in the other group.</summary>
    public bool IsCapability => string.Equals(Kind, RulesSupportBlockerKinds.Capability, StringComparison.Ordinal);
}

/// <summary>
/// Derives a card's blockers from its decision (design Decision 4). Only a current, not-granted
/// card has blockers, and it always has at least one. Keys are distinct per card: a reason that
/// several faces record, such as <c>unsupported_layout</c>, counts once.
/// </summary>
internal static class RulesSupportBlockers
{
    /// <summary>The prefix of a face reason detail that names a keyword the engine cannot run; the library keeps it internal.</summary>
    public const string KeywordDetailPrefix = "keyword:";

    public static string Key(string kind, string code) => $"{kind}:{code}";

    /// <summary>
    /// The card's distinct blocker keys as (kind, code) in ordinal key order, which puts the
    /// capability group first because <c>capability:</c> sorts before every other kind; empty
    /// unless the decision is current and not granted.
    /// </summary>
    public static ImmutableArray<(string Kind, string Code)> KeysOf(CardSupportDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        if (decision.Granted || decision.Assessment.State != SupportAssessmentState.Current || decision.Assessment.Row is not { } row)
        {
            return [];
        }

        var keys = new HashSet<(string Kind, string Code)>();
        foreach (var face in row.Faces)
        {
            foreach (var reason in face.Reasons)
            {
                keys.Add(KeyOf(reason));
            }
        }

        foreach (var reason in decision.Assessment.TierReasons)
        {
            if (KeyOf(reason) is { } key)
            {
                keys.Add(key);
            }
        }

        if (decision.CatalogBlocker is { } catalogBlocker)
        {
            keys.Add((RulesSupportBlockerKinds.Catalog, catalogBlocker));
        }

        if (keys.Count == 0 && decision.UnsupportedReason is { } unsupported)
        {
            keys.Add((RulesSupportBlockerKinds.Reason, unsupported));
        }

        return
        [
            .. keys.OrderBy(static key => Key(key.Kind, key.Code), StringComparer.Ordinal),
        ];
    }

    /// <summary>The card's blockers with their labels, in <see cref="KeysOf"/> order.</summary>
    public static ImmutableArray<RulesSupportBlocker> Of(CardSupportDecision decision, CapabilityTaxonomy taxonomy) =>
        [.. KeysOf(decision).Select(key => Describe(key.Kind, key.Code, taxonomy))];

    /// <summary>The blocker for a key, labelled; a capability missing from the taxonomy is labelled with its raw id.</summary>
    public static RulesSupportBlocker Describe(string kind, string code, CapabilityTaxonomy taxonomy)
    {
        ArgumentNullException.ThrowIfNull(taxonomy);
        return kind switch
        {
            RulesSupportBlockerKinds.Capability when taxonomy.Find(code) is { } capability =>
                new RulesSupportBlocker(kind, code, capability.Name, capability.Rules),
            RulesSupportBlockerKinds.Capability => new RulesSupportBlocker(kind, code, code, []),
            RulesSupportBlockerKinds.Keyword => new RulesSupportBlocker(kind, code, RulesSupportLabels.ForKeyword(code), []),
            RulesSupportBlockerKinds.Production => new RulesSupportBlocker(kind, code, RulesSupportLabels.ForProduction(code), []),
            RulesSupportBlockerKinds.Characteristic => new RulesSupportBlocker(kind, code, RulesSupportLabels.ForCharacteristic(code), []),
            _ => new RulesSupportBlocker(kind, code, RulesSupportLabels.ForCode(code), []),
        };
    }

    /// <summary>
    /// A face reason's key: its capability when it names one; a <c>keyword:</c> detail; a
    /// characteristic detail; otherwise the reason's code.
    /// </summary>
    public static (string Kind, string Code) KeyOf(SupportManifestFaceReason reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        if (reason.Capability is { Length: > 0 } capability)
        {
            return (RulesSupportBlockerKinds.Capability, capability);
        }

        if (reason.Detail is { } detail &&
            detail.StartsWith(KeywordDetailPrefix, StringComparison.Ordinal) &&
            detail.Length > KeywordDetailPrefix.Length)
        {
            return (RulesSupportBlockerKinds.Keyword, detail[KeywordDetailPrefix.Length..]);
        }

        if (string.Equals(reason.Code, CompilationReasons.CharacteristicNotModeled, StringComparison.Ordinal) &&
            reason.Detail is { Length: > 0 } characteristic)
        {
            return (RulesSupportBlockerKinds.Characteristic, characteristic);
        }

        return (RulesSupportBlockerKinds.Reason, reason.Code);
    }

    /// <summary>
    /// A tier reason's key: none for <c>not_complete</c>, whose face reasons say why; the
    /// production for <c>template_untested</c>; otherwise the reason's code.
    /// </summary>
    public static (string Kind, string Code)? KeyOf(SupportTierReason reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return reason.Code switch
        {
            SupportTierReasons.NotComplete => null,
            SupportTierReasons.TemplateUntested when reason.Detail is { Length: > 0 } production =>
                (RulesSupportBlockerKinds.Production, production),
            _ => (RulesSupportBlockerKinds.Reason, reason.Code),
        };
    }
}
