using System.Globalization;
using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>The stored price columns of one print.</summary>
internal sealed record StoredPrices(
    decimal? Usd,
    decimal? UsdFoil,
    decimal? UsdEtched,
    decimal? Eur,
    decimal? EurFoil,
    decimal? Tix);

/// <summary>
/// Available finishes and raw prices, ported from Phoenix
/// <c>CardPresentation.available_finishes/1</c> and <c>market_prices/1</c>.
/// </summary>
internal sealed class FinishPriceProductRule : IProductRule
{
    private static readonly string[] Finishes = ["nonfoil", "foil", "etched"];

    /// <summary>
    /// The stored nonfoil, foil, and etched flags in that order. When none is set, a
    /// finish is available when the provider finish list names it or the payload's flag of
    /// the same name is JSON <c>true</c>.
    /// </summary>
    public static IReadOnlyList<string> AvailableFinishes(
        bool nonfoil,
        bool foil,
        bool etched,
        ProviderPayload payload)
    {
        var stored = new List<string>(3);
        if (nonfoil)
        {
            stored.Add("nonfoil");
        }

        if (foil)
        {
            stored.Add("foil");
        }

        if (etched)
        {
            stored.Add("etched");
        }

        if (stored.Count > 0)
        {
            return stored;
        }

        var listed = payload.GetStrings("finishes");
        return [.. Finishes.Where(finish => listed.Contains(finish, StringComparer.Ordinal) || payload.IsTrue(finish))];
    }

    /// <summary>
    /// The stored decimal prices when any is stored, including <c>tix</c>; otherwise the
    /// provider's <c>prices</c> object, each value parsed as a decimal that keeps its scale.
    /// </summary>
    public static CatalogPrices MarketPrices(StoredPrices stored, ProviderPayload payload)
    {
        ArgumentNullException.ThrowIfNull(stored);

        if (stored.Usd is not null ||
            stored.UsdFoil is not null ||
            stored.UsdEtched is not null ||
            stored.Eur is not null ||
            stored.EurFoil is not null ||
            stored.Tix is not null)
        {
            return new CatalogPrices(stored.Usd, stored.UsdFoil, stored.UsdEtched, stored.Eur, stored.EurFoil, stored.Tix);
        }

        var prices = payload.GetObject("prices");
        return new CatalogPrices(
            ParseDecimal(prices.Get("usd")),
            ParseDecimal(prices.Get("usd_foil")),
            ParseDecimal(prices.Get("usd_etched")),
            ParseDecimal(prices.Get("eur")),
            ParseDecimal(prices.Get("eur_foil")),
            ParseDecimal(prices.Get("tix")));
    }

    /// <summary>
    /// Phoenix <c>parse_decimal/1</c>: absent, <c>null</c>, and <c>""</c> are no price; a
    /// string or number is parsed as written, so <c>"0.50"</c> keeps two decimals. A value
    /// <c>Decimal.new/1</c> would reject, which made Phoenix fail the request, is no price.
    /// </summary>
    public static decimal? ParseDecimal(JsonElement? value)
    {
        var text = value switch
        {
            { ValueKind: JsonValueKind.String } element => element.GetString(),
            { ValueKind: JsonValueKind.Number } element => element.GetRawText(),
            _ => null
        };

        return !string.IsNullOrEmpty(text) &&
               decimal.TryParse(
                   text,
                   NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                   CultureInfo.InvariantCulture,
                   out var parsed)
            ? parsed
            : null;
    }
}
