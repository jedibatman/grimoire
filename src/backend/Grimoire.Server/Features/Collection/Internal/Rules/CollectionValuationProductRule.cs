using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Rules;

/// <summary>The valuation statuses, Phoenix's <c>valuation_status</c> atoms.</summary>
internal static class CollectionValuationStatuses
{
    public const string Priced = "priced";
    public const string MissingFinish = "missing_finish";
    public const string MissingPrice = "missing_price";
}

/// <summary>One group's valuation: the status, and the unit price and estimate when priced.</summary>
internal sealed record CollectionValuation(string Status, decimal? UnitPriceUsd, decimal? EstimatedValueUsd)
{
    public static CollectionValuation MissingFinish { get; } = new(CollectionValuationStatuses.MissingFinish, null, null);

    public static CollectionValuation MissingPrice { get; } = new(CollectionValuationStatuses.MissingPrice, null, null);
}

/// <summary>
/// Phoenix <c>Collection.Valuation</c> (migrate-collection design Decision 4): the base price
/// per finish with the baseline fallbacks, the configured condition multipliers as decimals,
/// and the estimate <c>unit * (copies * multiplier)</c> in <see cref="decimal"/>, which keeps
/// the scale the multiplication produces exactly as Elixir <c>Decimal.mult/2</c> does
/// (<c>1.50 * 3.30</c> is <c>4.9500</c>).
/// </summary>
internal sealed class CollectionValuationProductRule : IProductRule
{
    /// <summary><c>config :grimoire, Grimoire.Collection.Valuation, condition_multipliers:</c>.</summary>
    private static readonly Dictionary<string, decimal> ConditionMultipliers = new Dictionary<string, decimal>(StringComparer.Ordinal)
    {
        ["mint"] = 1.10m,
        ["near_mint"] = 1.00m,
        ["light_played"] = 0.85m,
        ["moderately_played"] = 0.70m,
        ["heavily_played"] = 0.50m,
        ["damaged"] = 0.30m
    };

    public static decimal? ConditionMultiplier(string condition) =>
        ConditionMultipliers.TryGetValue(condition, out var multiplier) ? multiplier : null;

    /// <summary>
    /// <c>base_price_usd/2</c>: nonfoil uses the nonfoil price; foil falls back to nonfoil;
    /// etched falls back to foil, then nonfoil; <c>unknown</c> has none.
    /// </summary>
    public static decimal? BasePriceUsd(CatalogPrintValuationInputs print, string finish)
    {
        ArgumentNullException.ThrowIfNull(print);

        return finish switch
        {
            CollectionTokens.Nonfoil => print.PriceUsd,
            CollectionTokens.Foil => print.PriceUsdFoil ?? print.PriceUsd,
            CollectionTokens.Etched => print.PriceUsdEtched ?? print.PriceUsdFoil ?? print.PriceUsd,
            _ => null
        };
    }

    /// <summary>
    /// <c>valuation/4</c>: <c>missing_price</c> without a print, a price, or a multiplier;
    /// <c>missing_finish</c> only for <c>unknown</c> with a print.
    /// </summary>
    public static CollectionValuation Value(int copyCount, string finish, string condition, CatalogPrintValuationInputs? print)
    {
        if (print is null || copyCount <= 0)
        {
            return CollectionValuation.MissingPrice;
        }

        if (finish == CollectionTokens.UnknownFinish)
        {
            return CollectionValuation.MissingFinish;
        }

        if (BasePriceUsd(print, finish) is not { } unit || ConditionMultiplier(condition) is not { } multiplier)
        {
            return CollectionValuation.MissingPrice;
        }

        return new CollectionValuation(CollectionValuationStatuses.Priced, unit, unit * (copyCount * multiplier));
    }
}

/// <summary>
/// Phoenix <c>collection_stats_from_summaries/1</c>: the sum of priced estimates from
/// <c>0</c>, the copy total, the group count, and the groups by status.
/// </summary>
internal sealed class CollectionAggregatesProductRule : IProductRule
{
    public static CollectionAggregates Aggregate(IEnumerable<(int CopyCount, CollectionValuation Valuation)> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        var total = 0m;
        int copies = 0, unique = 0, priced = 0, missingFinish = 0, missingPrice = 0;
        foreach (var (copyCount, valuation) in groups)
        {
            unique++;
            copies += copyCount;
            if (valuation.EstimatedValueUsd is { } estimate)
            {
                total += estimate;
            }

            switch (valuation.Status)
            {
                case CollectionValuationStatuses.Priced:
                    priced++;
                    break;
                case CollectionValuationStatuses.MissingFinish:
                    missingFinish++;
                    break;
                case CollectionValuationStatuses.MissingPrice:
                    missingPrice++;
                    break;
            }
        }

        return new CollectionAggregates(total, copies, unique, priced, missingFinish, missingPrice);
    }
}
