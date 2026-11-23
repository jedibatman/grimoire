namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The currencies catalog display formatting supports.</summary>
public static class DisplayCurrencies
{
    public const string Usd = "USD";
    public const string Eur = "EUR";
}

/// <summary>
/// Locale-aware display strings built on the catalog's price and date display rules
/// (migrate-collection design Decision 3), so other features display money and times
/// exactly as catalog reads do.
/// </summary>
public interface ICatalogDisplayFormatting
{
    /// <summary>
    /// Phoenix <c>Localization.format_currency/3</c>: <c>$1,234.50</c> for USD in en-US,
    /// <c>US$1,234.50</c> in en-GB, and <c>€</c> for EUR; null for no value.
    /// </summary>
    /// <param name="value">The amount.</param>
    /// <param name="currency">A <see cref="DisplayCurrencies"/> code.</param>
    /// <param name="displayLocale">A <see cref="DisplayLocales"/> value.</param>
    string? FormatCurrency(decimal? value, string currency, string displayLocale);

    /// <summary>
    /// Phoenix <c>Localization.format_datetime/2</c> of a UTC instant:
    /// <c>Jul 16, 2010 3:04 PM UTC</c> in en-US and <c>16 Jul 2010 15:04 UTC</c> in en-GB;
    /// null for no value.
    /// </summary>
    string? FormatDateTime(DateTimeOffset? value, string displayLocale);
}
