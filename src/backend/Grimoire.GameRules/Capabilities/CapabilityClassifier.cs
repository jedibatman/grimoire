using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities;

/// <summary>
/// Detects capability requirements from a card snapshot. The detection is conservative inventory
/// for grouping unsupported cards by missing mechanic; it never proves a mechanic is implemented.
/// </summary>
public static class CapabilityClassifier
{
    private static readonly ImmutableArray<string> MultiFaceLayouts = ["adventure", "aftermath", "flip", "modal_dfc", "meld", "split", "transform"];

    private static readonly ImmutableArray<string> KeywordAbilities =
    [
        "Affinity", "Deathtouch", "Defender", "Double Strike", "Equip", "First Strike", "Flash", "Flying", "Haste", "Hexproof",
        "Improvise", "Indestructible", "Lifelink", "Menace", "Protection", "Prowess", "Reach", "Toxic", "Trample", "Vigilance", "Ward",
    ];

    /// <summary>
    /// A clause with a cost before a colon, such as "Sacrifice a creature: ...": 1 to 120 characters
    /// other than a line break, a colon, then one whitespace character (ASCII whitespace, U+0085, or
    /// a Unicode separator).
    /// </summary>
    private static readonly Regex ColonClause = new(
        @"[^\n]{1,120}:[\t\n\v\f\r \u0085\p{Z}]",
        RegexOptions.CultureInvariant,
        Regex.InfiniteMatchTimeout);

    /// <summary>A line break or a sentence break.</summary>
    private static readonly Regex ClauseBreak = new(@"\n|\. ", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    /// <summary>The requirements a snapshot implies, in a fixed order.</summary>
    public static ImmutableArray<CapabilityRequirement> RequirementsFor(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var text = SearchableText(snapshot);
        var found = ImmutableArray.CreateBuilder<CapabilityRequirement>();

        foreach (var reason in OrEmpty(snapshot.UnsupportedReasons))
        {
            found.Add(Requirement(reason, "support_status", "high", "unsupported_reason", ("support_status", CanonicalNames.Of(snapshot.SupportStatus))));
        }

        if (IsMultiFace(snapshot))
        {
            found.Add(Requirement(
                "multi_face_card",
                "layout",
                "high",
                "layout",
                ("layout", snapshot.Layout),
                ("face_names", RulesValue.List(OrEmpty(snapshot.FaceNames).Select(static name => (RulesValue)name)))));
        }

        AddSubtype(found, snapshot, "Aura", "attachment", "attachment");
        AddSubtype(found, snapshot, "Equipment", "attachment", "attachment");
        AddSubtype(found, snapshot, "Fortification", "attachment", "attachment");
        AddSubtype(found, snapshot, "Vehicle", "vehicle", "vehicle");
        if (snapshot is { IsLand: true, IsBasicLand: false } && HasAny(text, [": add ", "add one mana", "add {"]))
        {
            found.Add(Requirement("nonbasic_mana_source", "mana", "high", "oracle_text", ("is_land", true), ("is_basic_land", false)));
        }

        var keywords = Distinct(OrEmpty(snapshot.Keywords).Where(KeywordAbilities.Contains));
        if (!keywords.IsEmpty)
        {
            found.Add(Requirement("keyword_ability", "keyword", "high", "keywords", ("keywords", Texts(keywords))));
        }

        AddText(found, text, "station", "keyword_action", ["station"]);
        AddText(found, text, "triggered_ability", "triggered_ability", ["when ", "whenever ", "at the beginning "]);
        AddActivated(found, text);
        AddText(found, text, "goad", "combat_politics", ["goad", "goaded"]);
        AddText(found, text, "modal_choice", "choice", ["choose one", "choose one or both", "choose two", "spree"]);
        AddText(found, text, "political_choice", "choice",
            ["vote", "votes", "voting", "each opponent chooses", "each player chooses", "opponent may", "secretly choose"]);
        AddText(found, text, "static_modifier", "continuous_effect",
        [
            "gets +", "get +", "creatures you control get", "creatures you control have", "other creatures", "other artifacts",
            "can't attack", "can't block", "can't be blocked", "have indestructible", "has flying",
        ]);
        AddText(found, text, "targeting", "targeting", ["target "]);
        AddText(found, text, "search_library", "search", ["search your library"]);
        AddText(found, text, "shuffle_library", "shuffle", ["shuffle"]);
        if (text.Contains("create", StringComparison.Ordinal) && text.Contains(" token", StringComparison.Ordinal))
        {
            found.Add(Requirement("token_creation", "token", "medium", "oracle_text", ("matched", Texts(["create", " token"]))));
        }

        AddText(found, text, "proliferate", "counter", ["proliferate"]);
        AddText(found, text, "counter_manipulation", "counter", ["+1/+1 counter", "charge counter", "counters on", "counter on", "remove a counter"]);
        AddText(found, text, "replacement_or_prevention", "replacement_effect", ["would ", "instead", "prevent ", "as this", "as an", "enters tapped"]);
        if (HasAny(text, ["gain", "gains", "lose", "loses", "lost", "life total"]) && text.Contains("life", StringComparison.Ordinal))
        {
            found.Add(Requirement("life_gain_loss", "life_total", "medium", "oracle_text", ("matched", Texts(["life"]))));
        }

        AddText(found, text, "sacrifice", "zone_change", ["sacrifice"]);
        AddText(found, text, "graveyard_interaction", "graveyard", ["graveyard"]);
        AddText(found, text, "card_draw", "card_flow", ["draw a card", "draw two", "draw x"]);
        AddText(found, text, "cost_modification", "cost", ["costs {", "costs less", "additional cost", "affinity", "improvise", "convoke"]);
        AddText(found, text, "mana_ability", "mana", [": add ", "add one mana", "add {", "add x mana"]);
        AddText(found, text, "removal_effect", "removal", ["destroy target", "exile target", "deals damage"]);

        return [.. found.DistinctBy(static requirement => requirement.Code, StringComparer.Ordinal)];
    }

    private static void AddSubtype(ImmutableArray<CapabilityRequirement>.Builder found, CatalogCardSnapshot snapshot, string subtype, string code, string category)
    {
        if (OrEmpty(snapshot.Subtypes).Contains(subtype))
        {
            found.Add(Requirement(code, category, "high", "type_line", ("subtype", subtype)));
        }
    }

    private static void AddText(ImmutableArray<CapabilityRequirement>.Builder found, string text, string code, string category, ImmutableArray<string> needles)
    {
        var matched = Matching(text, needles);
        if (!matched.IsEmpty)
        {
            found.Add(Requirement(code, category, "medium", "oracle_text", ("matched", Texts(matched))));
        }
    }

    private static void AddActivated(ImmutableArray<CapabilityRequirement>.Builder found, string text)
    {
        var symbol = HasAny(text, ["{t}:", "{q}:"]);
        var colonClause = ClauseBreak.Split(text).Any(ColonClause.IsMatch);
        if (symbol || colonClause)
        {
            found.Add(Requirement(
                "activated_ability",
                "activated_ability",
                symbol ? "high" : "low",
                "oracle_text",
                ("matched", Texts([symbol ? "tap_or_untap_symbol" : "colon_clause"]))));
        }
    }

    private static CapabilityRequirement Requirement(
        string code,
        string category,
        string confidence,
        string source,
        params ImmutableArray<(string Key, RulesValue Value)> details) => new()
        {
            Code = code,
            Category = category,
            Confidence = confidence,
            Source = source,
            Details = RulesValue.Map(details),
        };

    private static bool IsMultiFace(CatalogCardSnapshot snapshot) =>
        (snapshot.Layout is { } layout && MultiFaceLayouts.Contains(layout)) ||
        OrEmpty(snapshot.FaceNames).Length > 1 ||
        OrEmpty(snapshot.FaceOracleTexts).Length > 1;

    /// <summary>The name, type line, text, keywords, and face texts, lowercased and joined by line.</summary>
    private static string SearchableText(CatalogCardSnapshot snapshot)
    {
        ImmutableArray<string?> card = [snapshot.Name, snapshot.TypeLine, snapshot.OracleText, string.Join(' ', OrEmpty(snapshot.Keywords))];
        var parts = card.Concat(OrEmpty(snapshot.FaceOracleTexts)).Where(static part => !string.IsNullOrWhiteSpace(part));
        return string.Join('\n', parts).ToLowerInvariant();
    }

    private static ImmutableArray<string> Matching(string text, ImmutableArray<string> needles) =>
        [.. needles.Where(needle => text.Contains(needle, StringComparison.Ordinal))];

    private static bool HasAny(string text, ImmutableArray<string> needles) => !Matching(text, needles).IsEmpty;

    private static RulesList Texts(ImmutableArray<string> values) => RulesValue.List(values.Select(static value => (RulesValue)value));
}
