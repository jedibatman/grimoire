using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;

namespace Grimoire.GameRules.Glossary;

/// <summary>A catalog keyword form, in catalog spelling, and the name of the keyword rule it is a form of.</summary>
public sealed record KeywordAlias(string Form, string Mechanic);

/// <summary>
/// The one committed glossary table: catalog keywords that are forms of a mechanic rather than its
/// name, each mapped to that mechanic's keyword-rule name. It holds no rule number and no rule
/// text. A form joins only when the keyword rule's own text says the form is that mechanic.
/// </summary>
public static class KeywordAliases
{
    /// <summary>The entries as written, grouped by mechanic; the default-run alias test checks them.</summary>
    internal static ImmutableArray<KeywordAlias> Entries { get; } =
    [
        // Landwalk: each walk form named for a land type or a kind of land.
        new("Islandwalk", "Landwalk"),
        new("Swampwalk", "Landwalk"),
        new("Forestwalk", "Landwalk"),
        new("Mountainwalk", "Landwalk"),
        new("Plainswalk", "Landwalk"),
        new("Desertwalk", "Landwalk"),
        new("Legendary landwalk", "Landwalk"),
        new("Nonbasic landwalk", "Landwalk"),

        // Cycling: typecycling, and each cycling form named for a card type, subtype, or supertype.
        new("Typecycling", "Cycling"),
        new("Landcycling", "Cycling"),
        new("Basic landcycling", "Cycling"),
        new("Plainscycling", "Cycling"),
        new("Islandcycling", "Cycling"),
        new("Swampcycling", "Cycling"),
        new("Mountaincycling", "Cycling"),
        new("Forestcycling", "Cycling"),
        new("Slivercycling", "Cycling"),
        new("Wizardcycling", "Cycling"),
        new("Halflingcycling", "Cycling"),

        // Partner: the other partner abilities.
        new("Partner with", "Partner"),
        new("Choose a background", "Partner"),
        new("Doctor's companion", "Partner"),

        // Variants the keyword rule names.
        new("Hexproof from", "Hexproof"),
        new("Multikicker", "Kicker"),
        new("Megamorph", "Morph"),
        new("Commander ninjutsu", "Ninjutsu"),
        new("Double agenda", "Hidden Agenda"),

        // The two halves of one keyword rule.
        new("Daybound", "Daybound and Nightbound"),
        new("Nightbound", "Daybound and Nightbound"),
    ];

    /// <summary>The table, keyed by the form lowered with <c>ToLowerInvariant</c>. It follows <see cref="Entries"/>, which it is built from.</summary>
    public static ImmutableSortedDictionary<string, KeywordAlias> All { get; } = From(Entries);

    /// <summary>A table keyed by each form lowered with <c>ToLowerInvariant</c>; the first of two equal keys wins.</summary>
    internal static ImmutableSortedDictionary<string, KeywordAlias> From(IEnumerable<KeywordAlias> entries)
    {
        var builder = SortedKeyed.Builder<KeywordAlias>();
        foreach (var entry in entries)
        {
            var key = entry.Form.ToLowerInvariant();
            if (!builder.ContainsKey(key))
            {
                builder.Add(key, entry);
            }
        }

        return builder.ToImmutable();
    }
}
