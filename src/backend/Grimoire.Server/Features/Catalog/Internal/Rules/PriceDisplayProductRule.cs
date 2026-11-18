using System.Globalization;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Localized price display, ported from Phoenix <c>CatalogJSON.build_prices_display/2</c>
/// and <c>Localization.format_currency/3</c>.
/// </summary>
internal sealed class PriceDisplayProductRule : IProductRule
{
    private const string Usd = "USD";
    private const string Eur = "EUR";

    /// <summary>
    /// One currency group: for <c>en-GB</c>, EUR when any EUR price exists, otherwise USD;
    /// for other locales, USD when any USD price exists, otherwise EUR. Only that group's
    /// non-null prices appear; the object is empty when no USD or EUR price exists.
    /// </summary>
    public static CatalogPricesDisplay Display(CatalogPrices prices, string displayLocale)
    {
        ArgumentNullException.ThrowIfNull(prices);

        var hasUsd = prices.Usd is not null || prices.UsdFoil is not null || prices.UsdEtched is not null;
        var hasEur = prices.Eur is not null || prices.EurFoil is not null;
        string[] preference = IsGreatBritain(displayLocale) ? [Eur, Usd] : [Usd, Eur];
        var currency = preference.FirstOrDefault(candidate => candidate == Usd ? hasUsd : hasEur);

        return currency switch
        {
            Usd => new CatalogPricesDisplay(
                Usd: Format(prices.Usd, Usd, displayLocale),
                UsdFoil: Format(prices.UsdFoil, Usd, displayLocale),
                UsdEtched: Format(prices.UsdEtched, Usd, displayLocale)),
            Eur => new CatalogPricesDisplay(
                Eur: Format(prices.Eur, Eur, displayLocale),
                EurFoil: Format(prices.EurFoil, Eur, displayLocale)),
            _ => new CatalogPricesDisplay()
        };
    }

    /// <summary>
    /// The prefix (<c>$</c> for en-US, <c>US$</c> for en-GB, <c>€</c>) and the value rounded
    /// half up to two decimals with comma thousands separators. A negative value keeps its
    /// sign after the prefix, as Phoenix wrote it.
    /// </summary>
    public static string? Format(decimal? value, string currency, string displayLocale)
    {
        if (value is not { } amount)
        {
            return null;
        }

        var prefix = currency == Eur ? "€" : IsGreatBritain(displayLocale) ? "US$" : "$";
        var rounded = decimal.Round(Math.Abs(amount), 2, MidpointRounding.AwayFromZero);
        var wholePart = decimal.Truncate(rounded);
        var cents = decimal.ToInt32((rounded - wholePart) * 100m);
        var whole = wholePart.ToString("0", CultureInfo.InvariantCulture);

        var builder = new StringBuilder(prefix);
        if (amount < 0)
        {
            builder.Append('-');
        }

        builder.Append(GroupThousands(whole));
        builder.Append('.');
        builder.Append(cents.ToString("00", CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    private static bool IsGreatBritain(string displayLocale)
    {
        return displayLocale == DisplayLocales.EnglishGreatBritain;
    }

    private static string GroupThousands(string digits)
    {
        var builder = new StringBuilder(digits.Length + (digits.Length / 3));
        for (var index = 0; index < digits.Length; index++)
        {
            if (index > 0 && (digits.Length - index) % 3 == 0)
            {
                builder.Append(',');
            }

            builder.Append(digits[index]);
        }

        return builder.ToString();
    }
}
