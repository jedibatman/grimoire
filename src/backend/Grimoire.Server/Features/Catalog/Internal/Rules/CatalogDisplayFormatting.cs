using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// <see cref="ICatalogDisplayFormatting"/> over <see cref="PriceDisplayProductRule"/>,
/// <see cref="DateTimeDisplayProductRule"/>, and <see cref="DateDisplayProductRule"/>.
/// </summary>
internal sealed class CatalogDisplayFormatting : ICatalogDisplayFormatting
{
    public string? FormatCurrency(decimal? value, string currency, string displayLocale)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);

        return currency is DisplayCurrencies.Usd or DisplayCurrencies.Eur
            ? PriceDisplayProductRule.Format(value, currency, displayLocale)
            : throw new ArgumentOutOfRangeException(nameof(currency), currency, "Only USD and EUR are displayed.");
    }

    public string? FormatDateTime(DateTimeOffset? value, string displayLocale) =>
        DateTimeDisplayProductRule.Format(value, displayLocale);

    public string? FormatDate(DateOnly? value, string displayLocale) =>
        DateDisplayProductRule.Format(value, displayLocale);
}
