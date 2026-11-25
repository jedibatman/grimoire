using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;

namespace Grimoire.Server.Features.Playtesting.Internal.Game;

/// <summary>
/// Checks a human's mapped input against the inputs the bound action publishes: every required
/// input is present, and every value is one of its input's options. A list input takes distinct
/// option values, as many as its bounds allow. Keys were already matched to declared inputs by
/// the engine's bind.
/// </summary>
internal static class PlaytestChoiceCheck
{
    /// <summary>Input kinds whose value is a list of option values.</summary>
    private static readonly ImmutableHashSet<string> ListKinds = ImmutableHashSet.Create(StringComparer.Ordinal, "object_ids", "attackers", "blockers");

    public static bool Accepts(ImmutableArray<ActionInput> inputs, RulesMap input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (inputs.IsDefaultOrEmpty)
        {
            return input.Entries.IsEmpty;
        }

        foreach (var declared in inputs)
        {
            if (!input.Entries.TryGetValue(declared.Key, out var value))
            {
                if (declared.Required)
                {
                    return false;
                }

                continue;
            }

            if (!(ListKinds.Contains(declared.Kind) ? AcceptsList(declared, value) : IsOption(declared, value)))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AcceptsList(ActionInput declared, RulesValue value)
    {
        if (value is not RulesList list)
        {
            return false;
        }

        var items = list.Items.IsDefault ? [] : list.Items;
        var min = declared.Min ?? 0;
        var max = declared.Max ?? declared.Options.Length;
        return items.Length >= min &&
            items.Length <= max &&
            items.All(item => IsOption(declared, item)) &&
            items.Distinct().Count() == items.Length;
    }

    private static bool IsOption(ActionInput declared, RulesValue value) =>
        !declared.Options.IsDefaultOrEmpty && declared.Options.Any(option => Equals(option.Value, value));
}
