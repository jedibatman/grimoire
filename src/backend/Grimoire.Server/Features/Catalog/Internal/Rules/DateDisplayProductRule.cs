using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>Date display, ported from Phoenix <c>Localization.format_date/2</c>.</summary>
internal sealed class DateDisplayProductRule : IProductRule
{
    private static readonly string[] MonthAbbreviations =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>
    /// <c>Jul 16, 2010</c> for en-US and <c>16 Jul 2010</c> for en-GB, with neither the
    /// day nor the year padded; <c>null</c> for no date.
    /// </summary>
    public static string? Format(DateOnly? date, string displayLocale)
    {
        if (date is not { } value)
        {
            return null;
        }

        var month = MonthAbbreviations[value.Month - 1];
        var day = value.Day.ToString(CultureInfo.InvariantCulture);
        var year = value.Year.ToString(CultureInfo.InvariantCulture);

        return displayLocale == DisplayLocales.EnglishGreatBritain
            ? $"{day} {month} {year}"
            : $"{month} {day}, {year}";
    }
}
