using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Glossary;

/// <summary>One rule of a mechanic: its number, its depth below the keyword rule, its text, and its examples.</summary>
public sealed record MechanicRule(string Number, int Depth, string Text, ImmutableArray<string> Examples)
{
    /// <summary>Prints the number, depth, and example count, never the text or examples.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Number = ").Append(Number)
            .Append(", Depth = ").Append(Depth.ToString(CultureInfo.InvariantCulture))
            .Append(", ExampleCount = ").Append((Examples.IsDefault ? 0 : Examples.Length).ToString(CultureInfo.InvariantCulture));
        return true;
    }
}

/// <summary>One capability a mechanic needs, and whether it is present.</summary>
public sealed record MechanicCapability(string Id, bool Present);

/// <summary>One keyword ability or keyword action of an edition, as the glossary derives it.</summary>
public sealed record Mechanic
{
    /// <summary>The identifier, a slug of the name, with the rule number appended on a clash.</summary>
    public required string Id { get; init; }

    /// <summary>The keyword rule's first line, trimmed, with one trailing period removed.</summary>
    public required string Name { get; init; }

    public required MechanicKind Kind { get; init; }

    /// <summary>The keyword rule's number, such as <c>702.9</c>.</summary>
    public required string RuleNumber { get; init; }

    /// <summary>The name, then each alias form whose target is the name, by lowered form.</summary>
    public required ImmutableArray<string> CatalogKeywords { get; init; }

    /// <summary>The keyword rule and every rule beneath it, in source order.</summary>
    public required ImmutableArray<MechanicRule> Rules { get; init; }

    /// <summary>The capabilities from the keyword table, productions, and rule anchors, in taxonomy order.</summary>
    public required ImmutableArray<MechanicCapability> Capabilities { get; init; }

    public required MechanicParserRecognition ParserRecognition { get; init; }

    public required MechanicEngineStatus EngineStatus { get; init; }

    /// <summary>The name lowered with <c>ToLowerInvariant</c>.</summary>
    internal string NormalizedName => Name.ToLowerInvariant();

    /// <summary>The catalog keywords, lowered.</summary>
    internal ImmutableArray<string> LoweredKeywords { get; init; } = [];

    /// <summary>Every text and example among the rules, lowered.</summary>
    internal ImmutableArray<string> LoweredTexts { get; init; } = [];
}

/// <summary>One search result, and why it matched; no match kind without a query.</summary>
public sealed record MechanicMatch(Mechanic Mechanic, MechanicMatchKind? Match);

/// <summary>
/// The rule-dependent glossary: its rules state, the ruleset it comes from, and its mechanics in
/// source order. Only the <see cref="GlossaryRulesState.Available"/> state holds mechanics.
/// </summary>
public sealed class MechanicGlossaryModel
{
    private readonly ImmutableSortedDictionary<string, Mechanic> byId;

    internal MechanicGlossaryModel(GlossaryRulesState rulesState, RulesetManifest? ruleset, ImmutableArray<Mechanic> mechanics)
    {
        RulesState = rulesState;
        Ruleset = ruleset;
        Mechanics = mechanics;
        var builder = SortedKeyed.Builder<Mechanic>();
        foreach (var mechanic in mechanics)
        {
            if (!builder.ContainsKey(mechanic.Id))
            {
                builder.Add(mechanic.Id, mechanic);
            }
        }

        byId = builder.ToImmutable();
    }

    public GlossaryRulesState RulesState { get; }

    /// <summary>The ruleset's provenance; null when there is no ruleset or the rules are unavailable.</summary>
    public RulesetManifest? Ruleset { get; }

    public ImmutableArray<Mechanic> Mechanics { get; }

    /// <summary>The mechanic with this identifier, matched ordinally, or null.</summary>
    public Mechanic? Find(string id) => byId.TryGetValue(id, out var mechanic) ? mechanic : null;
}
