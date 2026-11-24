using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Snapshots;
using static Grimoire.GameRules.Capabilities.Providers.ProviderSupport;

namespace Grimoire.GameRules.Capabilities.Providers;

/// <summary>The card-shape checks the pattern providers share.</summary>
internal static class PermanentShape
{
    private static readonly ImmutableArray<string> PermanentCardTypes = ["Artifact", "Creature", "Enchantment"];
    private static readonly ImmutableArray<string> UnmodeledSubtypes = ["Aura", "Equipment", "Fortification", "Vehicle"];

    public static bool OrdinaryLayout(CatalogCardSnapshot snapshot) => snapshot.Layout is null or "normal";

    /// <summary>Whether every card type is a modeled permanent type (artifact, creature, enchantment).</summary>
    public static bool OnlyPermanentTypes(CatalogCardSnapshot snapshot) =>
        OrEmpty(snapshot.CardTypes) is { IsEmpty: false } cardTypes && cardTypes.All(PermanentCardTypes.Contains);

    public static bool CastCostAuthored(CatalogCardSnapshot snapshot) =>
        OrEmpty(snapshot.ManaCosts).Any(static cost => !string.IsNullOrWhiteSpace(cost));

    public static bool SingleFaced(CatalogCardSnapshot snapshot) =>
        OrEmpty(snapshot.FaceNames).Length <= 1 && OrEmpty(snapshot.FaceOracleTexts).Length <= 1;

    /// <summary>Whether the card has no legendary supertype and no subtype the engine does not model.</summary>
    public static bool NoUnmodeledTypes(CatalogCardSnapshot snapshot) =>
        !OrEmpty(snapshot.Supertypes).Contains("Legendary") && !OrEmpty(snapshot.Subtypes).Any(UnmodeledSubtypes.Contains);

    public static bool IsCreature(CatalogCardSnapshot snapshot) => OrEmpty(snapshot.CardTypes).Contains("Creature");

    public static bool FixedIntegerStats(CatalogCardSnapshot snapshot) =>
        CapabilitySchema.IsIntegerStat(snapshot.Power) && CapabilitySchema.IsIntegerStat(snapshot.Toughness);

    public static CreatureCharacteristicsEffect Characteristics(CatalogCardSnapshot snapshot) =>
        new(snapshot.Power ?? "", snapshot.Toughness ?? "");
}

/// <summary>
/// Auras that enchant a creature and give it only fixed power/toughness changes or combat keywords.
/// Auras with any other text stay unsupported.
/// </summary>
internal sealed class SimpleAuras : ICapabilityProvider
{
    private static readonly Regex LineBreak = new("\n", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var eligible = StructurallyAuthored(snapshot) &&
            PermanentShape.OrdinaryLayout(snapshot) &&
            OrEmpty(snapshot.CardTypes) is ["Enchantment"] &&
            OrEmpty(snapshot.Subtypes).Contains("Aura") &&
            PermanentShape.CastCostAuthored(snapshot) &&
            PermanentShape.SingleFaced(snapshot) &&
            OrEmpty(snapshot.Keywords).All(static keyword => keyword == "Enchant") &&
            !string.IsNullOrWhiteSpace(snapshot.OracleText);
        return eligible && AuraEffects(snapshot.OracleText!) is { } effects ? Supported(snapshot, [], effects) : null;
    }

    private static ImmutableArray<CapabilityEffect>? AuraEffects(string text)
    {
        var lines = LineBreak.Split(text).Select(static line => line.Trim()).Where(static line => line.Length > 0).ToImmutableArray();
        if (lines is not ["Enchant creature", _, ..])
        {
            return null;
        }

        var modifiers = ImmutableArray.CreateBuilder<CapabilityEffect>();
        var keywords = ImmutableArray.CreateBuilder<string>();
        foreach (var line in lines.Skip(1))
        {
            if (!AddModifiers(line, modifiers, keywords))
            {
                return null;
            }
        }

        if (keywords.Count > 0)
        {
            modifiers.Add(KeywordModifier(Distinct(keywords)));
        }

        return [new AttachmentEffect("creature"), .. modifiers];
    }

    /// <summary>Adds one line's power/toughness change and collects its keyword; false when the line is not a modifier.</summary>
    private static bool AddModifiers(string line, ImmutableArray<CapabilityEffect>.Builder modifiers, ImmutableArray<string>.Builder keywords)
    {
        var match = ModifierLine.Match(line);
        if (!match.Success || (!match.Groups["power"].Success && !match.Groups["keyword"].Success))
        {
            return false;
        }

        if (match.Groups["power"].Success)
        {
            if (!TryDelta(match.Groups["power"].Value, out var power) || !TryDelta(match.Groups["toughness"].Value, out var toughness))
            {
                return false;
            }

            modifiers.Add(new PowerToughnessModifierEffect("attached_host", "static", power, toughness));
        }

        if (match.Groups["keyword"].Success)
        {
            keywords.Add(match.Groups["keyword"].Value);
        }

        return true;
    }

    private static KeywordModifierEffect KeywordModifier(ImmutableArray<string> keywords) => new("attached_host", "static", keywords);

    private static bool TryDelta(string value, out long delta) =>
        long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out delta);

    /// <summary>"gets +N/+N.", "has keyword.", or "gets +N/+N and has keyword."</summary>
    private static readonly Regex ModifierLine = new(
        @"^Enchanted creature (?:gets (?<power>[+-][0-9]+)/(?<toughness>[+-][0-9]+)(?: and has (?<keyword>defender|flying|reach|vigilance))?|has (?<keyword>defender|flying|reach|vigilance))\.$",
        RegexOptions.CultureInvariant,
        Regex.InfiniteMatchTimeout);
}

/// <summary>Nonland permanents whose whole text is "When this enters, draw a card" (or two cards).</summary>
internal sealed class EnterDrawTriggers : ICapabilityProvider
{
    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var eligible = StructurallyAuthored(snapshot) &&
            PermanentShape.OrdinaryLayout(snapshot) &&
            PermanentShape.OnlyPermanentTypes(snapshot) &&
            PermanentShape.CastCostAuthored(snapshot) &&
            PermanentShape.SingleFaced(snapshot) &&
            OrEmpty(snapshot.Keywords).IsEmpty &&
            PermanentShape.NoUnmodeledTypes(snapshot) &&
            (!PermanentShape.IsCreature(snapshot) || PermanentShape.FixedIntegerStats(snapshot));
        if (!eligible || DrawAmount(snapshot) is not { } amount)
        {
            return null;
        }

        var trigger = new TriggeredAbility("enters_battlefield", "self", new DrawCardsEffect(amount, false, "controller", null));
        ImmutableArray<CapabilityEffect> effects = PermanentShape.IsCreature(snapshot) ? [PermanentShape.Characteristics(snapshot)] : [];
        return Supported(snapshot, [trigger], effects);
    }

    private static long? DrawAmount(CatalogCardSnapshot snapshot)
    {
        var cardText = Normalize(snapshot.OracleText);
        if (!OrEmpty(snapshot.FaceOracleTexts).All(text => string.IsNullOrWhiteSpace(text) || Normalize(text) == cardText))
        {
            return null;
        }

        var cardTypes = OrEmpty(snapshot.CardTypes);
        var subject = cardTypes.Contains("Creature") ? "this creature"
            : cardTypes.Contains("Artifact") ? "this artifact"
            : cardTypes.Contains("Enchantment") ? "this enchantment"
            : null;
        if (subject is null || snapshot.OracleText is null)
        {
            return null;
        }

        return cardText == $"when {subject} enters draw a card" ? 1
            : cardText == $"when {subject} enters draw two cards" ? 2
            : null;
    }

    /// <summary>Lowercase words and digits only, with reminder text removed.</summary>
    private static string Normalize(string? text) => text is null
        ? ""
        : NonWord.Replace(ReminderText.Replace(text.ToLowerInvariant(), " "), " ").Trim();

    private static readonly Regex ReminderText = new(@"\([^)]*\)", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    private static readonly Regex NonWord = new("[^a-z0-9]+", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
}

/// <summary>Textless nonland permanents: vanilla creatures with fixed stats and textless artifacts or enchantments.</summary>
internal sealed class OrdinaryPermanents : ICapabilityProvider
{
    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var eligible = StructurallyAuthored(snapshot) &&
            snapshot.Name != "Grizzly Bears" &&
            PermanentShape.OrdinaryLayout(snapshot) &&
            PermanentShape.OnlyPermanentTypes(snapshot) &&
            PermanentShape.CastCostAuthored(snapshot) &&
            PermanentShape.SingleFaced(snapshot) &&
            string.IsNullOrWhiteSpace(snapshot.OracleText) &&
            OrEmpty(snapshot.FaceOracleTexts).All(string.IsNullOrWhiteSpace) &&
            OrEmpty(snapshot.Keywords).IsEmpty &&
            PermanentShape.NoUnmodeledTypes(snapshot);
        if (!eligible)
        {
            return null;
        }

        if (!PermanentShape.IsCreature(snapshot))
        {
            return Supported(snapshot, [], []);
        }

        return PermanentShape.FixedIntegerStats(snapshot) ? Supported(snapshot, [], [PermanentShape.Characteristics(snapshot)]) : null;
    }
}

/// <summary>Creatures whose whole text is combat keywords the engine models.</summary>
internal sealed class CombatKeywords : ICapabilityProvider
{
    public CardCapability? ForSnapshot(CatalogCardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var eligible = StructurallyAuthored(snapshot) &&
            PermanentShape.OrdinaryLayout(snapshot) &&
            PermanentShape.IsCreature(snapshot) &&
            PermanentShape.OnlyPermanentTypes(snapshot) &&
            PermanentShape.CastCostAuthored(snapshot) &&
            PermanentShape.SingleFaced(snapshot) &&
            PermanentShape.FixedIntegerStats(snapshot) &&
            PermanentShape.NoUnmodeledTypes(snapshot);
        if (!eligible || Keywords(snapshot) is not { } keywords || !TextCovered(snapshot, keywords))
        {
            return null;
        }

        return Supported(
            snapshot,
            [.. keywords.Select(static keyword => new KeywordAbility(keyword))],
            [PermanentShape.Characteristics(snapshot)]);
    }

    /// <summary>The card's keywords in lowercase, when there is at least one and every one is a combat keyword.</summary>
    private static ImmutableArray<string>? Keywords(CatalogCardSnapshot snapshot)
    {
        var printed = OrEmpty(snapshot.Keywords);
        if (printed.IsEmpty || !printed.All(static keyword => keyword is "Defender" or "Flying" or "Reach" or "Vigilance"))
        {
            return null;
        }

        return Distinct(printed.Select(static keyword => keyword.ToLowerInvariant()));
    }

    /// <summary>Whether every nonblank text is exactly the keywords, ignoring reminder text and punctuation.</summary>
    private static bool TextCovered(CatalogCardSnapshot snapshot, ImmutableArray<string> keywords)
    {
        var texts = OrEmpty(snapshot.FaceOracleTexts).Prepend(snapshot.OracleText).Where(static text => !string.IsNullOrWhiteSpace(text)).Select(static text => text!).ToImmutableArray();
        return !texts.IsEmpty && texts.All(text => Covered(text, keywords));
    }

    private static bool Covered(string text, ImmutableArray<string> keywords)
    {
        var normalized = NonLetter.Replace(ReminderText.Replace(text.ToLowerInvariant(), " "), " ").Trim();
        if (normalized.Length == 0)
        {
            return false;
        }

        foreach (var keyword in keywords)
        {
            normalized = normalized.Replace(keyword, "", StringComparison.Ordinal);
        }

        return normalized.Trim().Length == 0;
    }

    private static readonly Regex ReminderText = new(@"\([^)]*\)", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    private static readonly Regex NonLetter = new("[^a-z]+", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);
}
