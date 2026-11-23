using System.Globalization;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Date-time display, ported from Phoenix <c>Localization.format_datetime/2</c>: the date as
/// <see cref="DateDisplayProductRule"/> writes it, the time, and the zone label, joined by
/// spaces. Every target instant is shown in UTC, which Phoenix labels <c>UTC</c>.
/// </summary>
internal sealed class DateTimeDisplayProductRule : IProductRule
{
    private const string UtcLabel = "UTC";

    /// <summary>
    /// <c>Jul 16, 2010 3:04 PM UTC</c> for en-US (hour 0 is <c>12 AM</c>, hour 12 is
    /// <c>12 PM</c>, the hour unpadded) and <c>16 Jul 2010 15:04 UTC</c> for en-GB (24-hour,
    /// padded); <c>null</c> for no value.
    /// </summary>
    public static string? Format(DateTimeOffset? value, string displayLocale)
    {
        if (value is not { } instant)
        {
            return null;
        }

        var utc = instant.ToUniversalTime();
        var date = DateDisplayProductRule.Format(DateOnly.FromDateTime(utc.UtcDateTime), displayLocale);
        var minute = utc.Minute.ToString("00", CultureInfo.InvariantCulture);
        string time;
        if (displayLocale == DisplayLocales.EnglishGreatBritain)
        {
            time = $"{utc.Hour.ToString("00", CultureInfo.InvariantCulture)}:{minute}";
        }
        else
        {
            var (hour, meridiem) = utc.Hour switch
            {
                0 => (12, "AM"),
                < 12 => (utc.Hour, "AM"),
                12 => (12, "PM"),
                _ => (utc.Hour - 12, "PM")
            };
            time = $"{hour.ToString(CultureInfo.InvariantCulture)}:{minute} {meridiem}";
        }

        return $"{date} {time} {UtcLabel}";
    }
}
