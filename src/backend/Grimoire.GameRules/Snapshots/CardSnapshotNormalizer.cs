using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Snapshots;

/// <summary>Normalizes raw catalog card facts into engine-facing snapshots.</summary>
public static class CardSnapshotNormalizer
{
    private static readonly ImmutableArray<string> CardTypeNames =
    [
        "Artifact", "Battle", "Conspiracy", "Creature", "Dungeon", "Enchantment", "Instant", "Kindred", "Land", "Phenomenon",
        "Plane", "Planeswalker", "Scheme", "Sorcery", "Vanguard",
    ];

    /// <summary>Color codes in WUBRG order, then colorless.</summary>
    private static readonly ImmutableArray<string> ColorOrder = ["W", "U", "B", "R", "G", "C"];

    /// <summary>The supertype/subtype dash of a type line, with whitespace on both sides.</summary>
    private static readonly Regex TypeLineDash = new("[ \t\n\v\f\r]+[—-][ \t\n\v\f\r]+", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    private static readonly Regex LineBreak = new("\r\n|\r|\n", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    private static readonly Regex Whitespace = new("[ \t\n\v\f\r]+", RegexOptions.CultureInvariant, Regex.InfiniteMatchTimeout);

    /// <summary>Builds the snapshot of one card; an absent fact and a null fact normalize the same way.</summary>
    public static CatalogCardSnapshot Normalize(CatalogCardFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var faces = Faces(facts);
        ImmutableArray<string> faceTexts = [.. faces.Select(static face => NormalizeRulesText(face.OracleText) ?? "")];
        var typeLine = faces[0].TypeLine;
        var (supertypes, cardTypes, subtypes) = ParseTypeLine(typeLine);
        var basicLand = supertypes.Contains("Basic") && cardTypes.Contains("Land");
        var producedColors = basicLand ? ProducedColors(facts.Name, subtypes) : [];
        ImmutableArray<string> reasons =
            typeLine is null ? [CapabilityUnsupportedReasons.MissingTypeLine]
            : basicLand && producedColors.IsEmpty ? [CapabilityUnsupportedReasons.BasicLandManaUnknown]
            : basicLand ? []
            : [CapabilityUnsupportedReasons.CapabilityNotAuthored];

        return new CatalogCardSnapshot
        {
            OracleCardId = facts.OracleCardId,
            Name = facts.Name,
            FaceNames = OrEmpty(facts.FaceNames),
            Layout = facts.Layout,
            OracleText = NormalizeRulesText(facts.OracleText) ??
                NormalizeRulesText(string.Join("\n\n//\n\n", faceTexts.Where(static text => !string.IsNullOrWhiteSpace(text)))),
            FaceOracleTexts = faceTexts,
            ManaValue = ManaValue(facts.Cmc),
            ManaCosts = [.. faces.Select(static face => face.ManaCost).Where(static cost => !string.IsNullOrWhiteSpace(cost)).Select(static cost => cost!)],
            TypeLine = typeLine,
            Supertypes = supertypes,
            CardTypes = cardTypes,
            Subtypes = subtypes,
            Keywords = OrEmpty(facts.Keywords),
            ColorIdentity = ColorSorted(OrEmpty(facts.ColorIdentity).Where(ColorOrder.Contains)),
            Legalities = facts.Legalities ?? SortedKeyed.Empty<string>(),
            Power = facts.Power,
            Toughness = facts.Toughness,
            Loyalty = facts.Loyalty,
            Defense = facts.Defense,
            IsLegendary = supertypes.Contains("Legendary"),
            IsCreature = cardTypes.Contains("Creature"),
            IsLand = cardTypes.Contains("Land"),
            IsBasicLand = basicLand,
            IsCommanderEligible = (supertypes.Contains("Legendary") && cardTypes.Contains("Creature")) ||
                (facts.OracleText?.ToLowerInvariant().Contains("can be your commander", StringComparison.Ordinal) ?? false),
            ProducedManaColors = producedColors,
            SupportStatus = basicLand && reasons.IsEmpty ? SupportStatus.Supported : SupportStatus.Unsupported,
            UnsupportedReasons = reasons,
        };
    }

    /// <summary>A present list, or empty for an absent, null, or default one.</summary>
    private static ImmutableArray<T> OrEmpty<T>(ImmutableArray<T>? values) => values is { IsDefault: false } present ? present : [];

    /// <summary>
    /// Normalizes printed rules text: unified line endings, each line trimmed, blank edge lines
    /// dropped, and null for blank text.
    /// </summary>
    internal static string? NormalizeRulesText(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var lines = LineBreak.Split(value).Select(static line => line.Trim());
        var kept = lines.SkipWhile(static line => line.Length == 0).Reverse().SkipWhile(static line => line.Length == 0).Reverse();
        var joined = string.Join('\n', kept).Trim();
        return joined.Length == 0 ? null : joined;
    }

    /// <summary>The card's printed faces; a card without separate faces is one face of its payload.</summary>
    private static ImmutableArray<CatalogCardFace> Faces(CatalogCardFacts facts)
    {
        var payloadFace = new CatalogCardFace
        {
            Name = facts.PayloadName,
            ManaCost = facts.PayloadManaCost,
            TypeLine = facts.PayloadTypeLine,
            OracleText = facts.OracleText,
        };
        if (facts.CardFaces is not { IsDefaultOrEmpty: false } faces)
        {
            return [payloadFace];
        }

        return
        [
            .. faces.Select(face => new CatalogCardFace
            {
                Name = face.Name ?? payloadFace.Name,
                ManaCost = face.ManaCost ?? payloadFace.ManaCost,
                TypeLine = face.TypeLine ?? payloadFace.TypeLine,
                OracleText = face.OracleText ?? payloadFace.OracleText,
            }),
        ];
    }

    private static (ImmutableArray<string> Supertypes, ImmutableArray<string> CardTypes, ImmutableArray<string> Subtypes) ParseTypeLine(string? typeLine)
    {
        if (typeLine is null)
        {
            return ([], [], []);
        }

        var halves = TypeLineDash.Split(typeLine, 2);
        var left = Words(halves[0]);
        ImmutableArray<string> cardTypes = [.. left.Where(CardTypeNames.Contains)];
        ImmutableArray<string> supertypes = [.. left.Where(word => !cardTypes.Contains(word))];
        return (supertypes, cardTypes, halves.Length > 1 ? Words(halves[1]) : []);
    }

    private static ImmutableArray<string> Words(string text) => [.. Whitespace.Split(text).Where(static word => word.Length > 0)];

    /// <summary>
    /// The colors a basic land taps for: one per basic land subtype, or colorless for Wastes and
    /// Snow-Covered Wastes, which have no subtype.
    /// </summary>
    private static ImmutableArray<string> ProducedColors(string name, ImmutableArray<string> subtypes) =>
        subtypes.IsEmpty && name is "Wastes" or "Snow-Covered Wastes" ? ["C"] : ColorSorted(subtypes.Select(BasicLandColor).OfType<string>());

    /// <summary>The whole mana value, or null when the value is negative or out of range.</summary>
    private static long? ManaValue(decimal? cmc) =>
        cmc is { } value && value >= 0 && decimal.Truncate(value) <= long.MaxValue ? (long)decimal.Truncate(value) : null;

    private static string? BasicLandColor(string subtype) => subtype switch
    {
        "Plains" => "W",
        "Island" => "U",
        "Swamp" => "B",
        "Mountain" => "R",
        "Forest" => "G",
        _ => null,
    };

    private static ImmutableArray<string> ColorSorted(IEnumerable<string> colors) =>
        StableSort.By(colors.Distinct(StringComparer.Ordinal), ColorOrder.IndexOf, StableSort.Integers);
}
