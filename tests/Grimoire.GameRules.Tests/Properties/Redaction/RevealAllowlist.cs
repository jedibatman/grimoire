using System.Collections.Immutable;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Engine;
using Grimoire.GameRules.Tests.Support;

namespace Grimoire.GameRules.Tests.Properties.Redaction;

/// <summary>One reviewed place where a hidden card may be shown, and why.</summary>
internal sealed record RevealAllowance(string Name, string Where, string Reason);

/// <summary>
/// A hidden card one allowance showed: the action, the allowance, the object, what was shown without
/// its identifiers (<see cref="Content"/>), and the whole removed payload as canonical JSON
/// (<see cref="Payload"/>).
/// </summary>
internal sealed record ShownCard(string ActionId, string Allowance, string ObjectId, string CardId, string Content, string Payload);

/// <summary>
/// The reviewed reveal allowlist. It is deliberately small: two places where a seat's own legal
/// actions show that seat's own library cards. Projections have no entry: a projection carries no
/// event log, so a public reveal such as <c>card_revealed</c> never puts a hidden identifier into
/// one, and any hidden identifier found in a projection is a leak. Every other seat's legal actions,
/// and the public and unseated viewers, get no actions at all.
/// </summary>
internal static class RevealAllowlist
{
    public const string SearchOptions = "search_options";
    public const string ScryCard = "scry_card";

    public static readonly ImmutableArray<RevealAllowance> Entries =
    [
        new(
            SearchOptions,
            "the whole options list of a library_card input in the searching seat's own legal actions",
            "A search lets its controller look through their own library for a matching card (rule 701.19); only that seat is offered the action."),
        new(
            ScryCard,
            "the card entry of each scry_bottom option's details in the scrying seat's own pass action",
            "Scry 1 lets its controller look at the top card of their own library before choosing (rule 701.18); only that seat is offered the choice."),
    ];

    /// <summary>
    /// Removes every allowed payload from a seat's legal actions. The leak scan runs on the stripped
    /// actions, and each removed card is checked separately against the seat's own library.
    /// </summary>
    public static (ImmutableArray<GameAction> Actions, ImmutableArray<ShownCard> Shown) Strip(ImmutableArray<GameAction> actions)
    {
        var shown = ImmutableArray.CreateBuilder<ShownCard>();
        ImmutableArray<GameAction> stripped =
        [
            .. actions.Select(action => action with
            {
                Inputs = [.. action.Inputs.Select(input => StripInput(action.Id, input, shown))],
            }),
        ];
        return (stripped, shown.ToImmutable());
    }

    private static ActionInput StripInput(string actionId, ActionInput input, ImmutableArray<ShownCard>.Builder shown)
    {
        if (string.Equals(input.Kind, "library_card", StringComparison.Ordinal))
        {
            foreach (var option in input.Options)
            {
                // The content leaves out the identifier, which a permutation keeps, and the value, which repeats it.
                var content = TestGames.Canonical(option with { Id = string.Empty, Value = RulesValue.Null });
                shown.Add(new ShownCard(actionId, SearchOptions, ValueText(option.Value) ?? option.Id, Text(option.Details, "card_id"), content, TestGames.Canonical(option)));
            }

            return input with { Options = [] };
        }

        if (string.Equals(input.Key, "scry_bottom", StringComparison.Ordinal))
        {
            return input with
            {
                Options =
                [
                    .. input.Options.Select(option =>
                    {
                        if (!option.Details.Entries.TryGetValue("card", out var card) || card is not RulesMap cardMap)
                        {
                            return option;
                        }

                        var content = Json(RulesValue.Map(cardMap.Entries.Remove("id")));
                        shown.Add(new ShownCard(actionId, ScryCard, Text(cardMap, "id"), Text(cardMap, "card_id"), content, Json(cardMap)));
                        return option with { Details = RulesValue.Map(option.Details.Entries.Remove("card")) };
                    }),
                ],
            };
        }

        return input;
    }

    private static string Json(RulesValue value) => System.Text.Encoding.UTF8.GetString(CanonicalWriter.Write(value));

    private static string? ValueText(RulesValue value) => value is RulesText text ? text.Value : null;

    private static string Text(RulesMap map, string key) =>
        map.Entries.TryGetValue(key, out var value) && value is RulesText text ? text.Value : string.Empty;
}
