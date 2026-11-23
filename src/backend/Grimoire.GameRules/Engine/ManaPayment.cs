using System.Collections.Immutable;
using System.Globalization;
using Grimoire.GameRules.Canonical;
using Grimoire.GameRules.Capabilities;

namespace Grimoire.GameRules.Engine;

/// <summary>
/// Mana pool and cost arithmetic: adding mana, spending it, paying a cost, adjusting generic
/// amounts, and reading printed mana costs. Restricted mana is spent only when its restriction
/// allows the spend, which only a cast of a matching card type does.
/// </summary>
internal static class ManaPayment
{
    /// <summary>The colors a cost names specifically, in the order they are paid.</summary>
    private static readonly ImmutableArray<ManaColor> SpecificOrder =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless];

    /// <summary>The pool entries generic costs draw from, in the order they are tried.</summary>
    private static readonly ImmutableArray<ManaColor> GenericOrder =
        [ManaColor.Generic, ManaColor.Colorless, ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    /// <summary>The five colors in WUBRG order.</summary>
    internal static readonly ImmutableArray<ManaColor> Colors =
        [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green];

    /// <summary>Reads a color code (<c>W</c>, <c>U</c>, <c>B</c>, <c>R</c>, <c>G</c>, <c>C</c>) or a lowercase color name.</summary>
    internal static bool TryParseColor(string? text, out ManaColor color)
    {
        ManaColor? parsed = text switch
        {
            "W" or "white" => ManaColor.White,
            "U" or "blue" => ManaColor.Blue,
            "B" or "black" => ManaColor.Black,
            "R" or "red" => ManaColor.Red,
            "G" or "green" => ManaColor.Green,
            "C" or "colorless" => ManaColor.Colorless,
            _ => null,
        };
        color = parsed ?? ManaColor.Generic;
        return parsed is not null;
    }

    internal static long Amount(ManaPool pool, ManaColor color) => color switch
    {
        ManaColor.White => pool.White,
        ManaColor.Blue => pool.Blue,
        ManaColor.Black => pool.Black,
        ManaColor.Red => pool.Red,
        ManaColor.Green => pool.Green,
        ManaColor.Colorless => pool.Colorless,
        _ => pool.Generic,
    };

    internal static long Amount(Cost cost, ManaColor color) => color switch
    {
        ManaColor.White => cost.White,
        ManaColor.Blue => cost.Blue,
        ManaColor.Black => cost.Black,
        ManaColor.Red => cost.Red,
        ManaColor.Green => cost.Green,
        ManaColor.Colorless => cost.Colorless,
        _ => cost.Generic,
    };

    /// <summary>The pool with <paramref name="delta"/> added to one unrestricted amount.</summary>
    internal static ManaPool AddAmount(ManaPool pool, ManaColor color, long delta) => color switch
    {
        ManaColor.White => pool with { White = pool.White + delta },
        ManaColor.Blue => pool with { Blue = pool.Blue + delta },
        ManaColor.Black => pool with { Black = pool.Black + delta },
        ManaColor.Red => pool with { Red = pool.Red + delta },
        ManaColor.Green => pool with { Green = pool.Green + delta },
        ManaColor.Colorless => pool with { Colorless = pool.Colorless + delta },
        _ => pool with { Generic = pool.Generic + delta },
    };

    /// <summary>Adds <paramref name="produced"/> to <paramref name="pool"/>; restricted entries keep their order.</summary>
    internal static ManaPool Add(ManaPool pool, ManaPool produced)
    {
        var sum = GenericOrder.Aggregate(pool, (current, color) => AddAmount(current, color, Amount(produced, color)));
        var restricted = produced.Restricted.Where(static entry => entry.Amount > 0).ToImmutableArray();
        return restricted.IsEmpty ? sum : sum with { Restricted = sum.Restricted.AddRange(restricted) };
    }

    /// <summary>Every unit in the pool, restricted or not.</summary>
    internal static long Total(ManaPool pool) => UnrestrictedTotal(pool) + pool.Restricted.Sum(static entry => entry.Amount);

    /// <summary>The units that can pay for a spend; <paramref name="castCardTypes"/> is null unless the spend is a cast.</summary>
    internal static long PayableTotal(ManaPool pool, ImmutableArray<string>? castCardTypes) =>
        UnrestrictedTotal(pool) +
        pool.Restricted.Where(entry => Allows(entry.Restriction, castCardTypes)).Sum(static entry => entry.Amount);

    /// <summary>
    /// Pays a cost from a pool: each specific color first, then generic from the pool's generic,
    /// colorless, and colored mana in that order. A failure is <c>insufficient_mana</c> with the
    /// color that could not be paid.
    /// </summary>
    internal static RulesResult<ManaPool> Pay(Cost cost, ManaPool pool, ImmutableArray<string>? castCardTypes)
    {
        foreach (var color in SpecificOrder)
        {
            for (var paid = 0L; paid < Amount(cost, color); paid++)
            {
                if (!TrySpend(pool, color, castCardTypes, out pool))
                {
                    return InsufficientMana(color);
                }
            }
        }

        if (cost.Generic <= 0)
        {
            return RulesResult.Success(pool);
        }

        if (PayableTotal(pool, castCardTypes) < cost.Generic)
        {
            return InsufficientMana(ManaColor.Generic);
        }

        for (var paid = 0L; paid < cost.Generic; paid++)
        {
            foreach (var color in GenericOrder)
            {
                if (TrySpend(pool, color, castCardTypes, out var spent))
                {
                    pool = spent;
                    break;
                }
            }
        }

        return RulesResult.Success(pool);
    }

    /// <summary>True when the pool can pay the cost; a null cost is free.</summary>
    internal static bool CanPay(Cost? cost, ManaPool pool, ImmutableArray<string>? castCardTypes) =>
        cost is null || Pay(cost, pool, castCardTypes).IsSuccess;

    /// <summary>The cost with more generic mana; a null cost becomes a generic-only cost when the amount is positive.</summary>
    internal static Cost? AddGeneric(Cost? cost, long amount) =>
        amount <= 0 ? cost : cost is null ? new Cost { Generic = amount } : cost with { Generic = cost.Generic + amount };

    /// <summary>The cost with less generic mana, never below zero.</summary>
    internal static Cost? ReduceGeneric(Cost? cost, long amount) =>
        amount <= 0 || cost is null ? cost : cost with { Generic = Math.Max(cost.Generic - amount, 0) };

    /// <summary>
    /// Reads a printed mana cost such as <c>{2}{U}{U}</c>. Numbers are generic, <c>{X}</c> adds
    /// nothing, and W, U, B, R, G, and C add one each; any other symbol is unsupported. Null text is
    /// a null cost.
    /// </summary>
    internal static bool TryParseCost(string? text, out Cost? cost)
    {
        cost = null;
        if (text is null)
        {
            return true;
        }

        var parsed = new Cost();
        var index = 0;
        while ((index = text.IndexOf('{', index)) >= 0)
        {
            var end = text.IndexOf('}', index + 1);
            if (end < 0)
            {
                break;
            }

            var symbol = text[(index + 1)..end];
            index = end + 1;
            if (symbol.Length > 0 && symbol.All(char.IsAsciiDigit))
            {
                if (!long.TryParse(symbol, NumberStyles.None, CultureInfo.InvariantCulture, out var generic))
                {
                    return false;
                }

                parsed = parsed with { Generic = parsed.Generic + generic };
            }
            else if (symbol == "X")
            {
                continue;
            }
            else if (symbol.Length == 1 && TryParseColor(symbol, out var color))
            {
                parsed = color switch
                {
                    ManaColor.White => parsed with { White = parsed.White + 1 },
                    ManaColor.Blue => parsed with { Blue = parsed.Blue + 1 },
                    ManaColor.Black => parsed with { Black = parsed.Black + 1 },
                    ManaColor.Red => parsed with { Red = parsed.Red + 1 },
                    ManaColor.Green => parsed with { Green = parsed.Green + 1 },
                    _ => parsed with { Colorless = parsed.Colorless + 1 },
                };
            }
            else
            {
                return false;
            }
        }

        cost = parsed;
        return true;
    }

    /// <summary>A cost as an event or input detail.</summary>
    internal static RulesMap CostValue(Cost cost) => RulesValue.Map(
        GenericOrder.Select(color => (CanonicalNames.Of(color), (RulesValue)Amount(cost, color))));

    /// <summary>Produced mana as an event detail: each nonzero amount by color name, and any restricted entries.</summary>
    internal static RulesMap ProducedValue(ManaPool produced)
    {
        var amounts = GenericOrder
            .Where(color => Amount(produced, color) > 0)
            .Select(color => (CanonicalNames.Of(color), (RulesValue)Amount(produced, color)));
        if (produced.Restricted.IsEmpty)
        {
            return RulesValue.Map(amounts);
        }

        var restricted = RulesValue.List(produced.Restricted.Select(static entry => (RulesValue)RulesValue.Map(
        [
            ("color", CanonicalNames.Of(entry.Color)),
            ("amount", entry.Amount),
            ("restriction", RestrictionValue(entry.Restriction)),
        ])));
        return RulesValue.Map(amounts.Append(("restricted", restricted)));
    }

    internal static RulesMap RestrictionValue(ManaRestriction restriction) => RulesValue.Map(
    [
        ("type", restriction.Type),
        ("card_types", RulesValue.List((restriction.CardTypes.IsDefault ? [] : restriction.CardTypes).Select(static type => (RulesValue)type))),
    ]);

    private static long UnrestrictedTotal(ManaPool pool) => GenericOrder.Sum(color => Amount(pool, color));

    /// <summary>Spends one unit: unrestricted first, then the first restricted entry of the color that allows the spend.</summary>
    private static bool TrySpend(ManaPool pool, ManaColor color, ImmutableArray<string>? castCardTypes, out ManaPool spent)
    {
        if (Amount(pool, color) > 0)
        {
            spent = AddAmount(pool, color, -1);
            return true;
        }

        for (var index = 0; index < pool.Restricted.Length; index++)
        {
            var entry = pool.Restricted[index];
            if (entry.Color == color && Allows(entry.Restriction, castCardTypes))
            {
                spent = pool with
                {
                    Restricted = entry.Amount > 1
                        ? pool.Restricted.SetItem(index, entry with { Amount = entry.Amount - 1 })
                        : pool.Restricted.RemoveAt(index),
                };
                return true;
            }
        }

        spent = pool;
        return false;
    }

    /// <summary>A <c>cast_card_type</c> restriction allows a cast of a card sharing one of its card types.</summary>
    private static bool Allows(ManaRestriction restriction, ImmutableArray<string>? castCardTypes) =>
        restriction.Type == "cast_card_type" &&
        castCardTypes is { } spendTypes &&
        !restriction.CardTypes.IsDefaultOrEmpty &&
        restriction.CardTypes.Any(type => spendTypes.Contains(type, StringComparer.Ordinal));

    private static RulesResult<ManaPool> InsufficientMana(ManaColor color) =>
        RulesResult.Failure<ManaPool>(RulesErrorCodes.InsufficientMana, CanonicalNames.Of(color));
}
