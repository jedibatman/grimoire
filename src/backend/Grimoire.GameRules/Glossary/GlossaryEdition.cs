using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Grimoire.GameRules.Snapshots;

namespace Grimoire.GameRules.Glossary;

/// <summary>
/// One stored rule of an edition: its number, its order position, its text with continuation lines,
/// and its examples. The text is rules text: derive from it, never print or log it.
/// </summary>
public sealed record GlossaryEditionRule(string Number, long OrderIndex, string Body, ImmutableArray<string> Examples)
{
    /// <summary>Prints the number, order, and example count, never the text or examples.</summary>
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("Number = ").Append(Number)
            .Append(", OrderIndex = ").Append(OrderIndex.ToString(CultureInfo.InvariantCulture))
            .Append(", ExampleCount = ").Append((Examples.IsDefault ? 0 : Examples.Length).ToString(CultureInfo.InvariantCulture));
        return true;
    }
}

/// <summary>The latest completed ruleset's provenance and its stored rules with text.</summary>
public sealed record GlossaryEdition(RulesetManifest Ruleset, ImmutableArray<GlossaryEditionRule> Rules);

/// <summary>One taxonomy capability, in taxonomy order: its identifier, whether it is present, and its rule anchors.</summary>
public sealed record GlossaryCapability(string Id, bool Present, ImmutableArray<string> Rules);
