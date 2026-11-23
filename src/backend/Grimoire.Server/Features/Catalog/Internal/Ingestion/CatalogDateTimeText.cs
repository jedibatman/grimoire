using System.Globalization;
using System.Text.RegularExpressions;

namespace Grimoire.Server.Features.Catalog.Internal.Ingestion;

/// <summary>
/// The Elixir date and time conversions the Phoenix import and seed builder use.
/// </summary>
internal static partial class CatalogDateTimeText
{
    /// <summary>
    /// Phoenix <c>parse_datetime/1</c>: <c>DateTime.from_iso8601/1</c>, which requires an
    /// offset, then truncation to whole seconds, in UTC. <see langword="null"/> stays
    /// <see langword="null"/>. Text Elixir rejects throws <see cref="FormatException"/>,
    /// as Phoenix's match on <c>{:ok, …}</c> raises.
    /// </summary>
    public static DateTimeOffset? ParseTruncated(string? value)
    {
        if (value is null)
        {
            return null;
        }

        return TryParseIso8601(value, out var parsed)
            ? TruncateToSeconds(parsed)
            : throw new FormatException("The timestamp is not an ISO 8601 date and time with an offset.");
    }

    /// <summary>
    /// <c>DateTime.from_iso8601/1</c>: an extended date and time separated by <c>T</c> or a
    /// space, optional fractional seconds, and an offset of <c>Z</c>, <c>±HH:MM</c>,
    /// <c>±HHMM</c>, or <c>±HH</c> (but not <c>-00:00</c>), converted to UTC.
    /// </summary>
    public static bool TryParseIso8601(string value, out DateTimeOffset parsed)
    {
        ArgumentNullException.ThrowIfNull(value);
        parsed = default;

        var match = Iso8601Pattern().Match(value);
        if (!match.Success)
        {
            return false;
        }

        var offsetText = match.Groups["offset"].Value;
        var offset = TimeSpan.Zero;
        if (offsetText != "Z")
        {
            var sign = offsetText[0] == '-' ? -1 : 1;
            var hours = int.Parse(match.Groups["oh"].Value, CultureInfo.InvariantCulture);
            var minutes = match.Groups["om"].Success
                ? int.Parse(match.Groups["om"].Value, CultureInfo.InvariantCulture)
                : 0;
            if (sign < 0 && hours == 0 && minutes == 0)
            {
                return false;
            }

            if (hours > 23 || minutes > 59)
            {
                return false;
            }

            offset = sign * new TimeSpan(hours, minutes, 0);
        }

        var fraction = match.Groups["fraction"].Success ? match.Groups["fraction"].Value : string.Empty;
        var microseconds = fraction.Length == 0
            ? 0
            : int.Parse(fraction.PadRight(6, '0')[..6], CultureInfo.InvariantCulture);

        if (!DateOnly.TryParseExact(
                match.Groups["date"].Value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            return false;
        }

        var hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture);
        var second = int.Parse(match.Groups["second"].Value, CultureInfo.InvariantCulture);
        if (hour > 23 || minute > 59 || second > 59)
        {
            return false;
        }

        var local = new DateTime(date, new TimeOnly(hour, minute, second), DateTimeKind.Unspecified)
            .AddTicks(microseconds * 10L);
        parsed = new DateTimeOffset(local, offset).ToUniversalTime();
        return true;
    }

    /// <summary>Drops fractional seconds and converts to UTC.</summary>
    public static DateTimeOffset TruncateToSeconds(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
    }

    /// <summary><c>DateTime.to_iso8601/1</c> of a second-precision UTC value: <c>2026-06-01T21:36:01Z</c>.</summary>
    public static string FormatSeconds(DateTimeOffset value)
    {
        return TruncateToSeconds(value).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// <c>DateTime.to_iso8601/1</c> of <c>DateTime.utc_now/0</c>, which carries microsecond
    /// precision: <c>2026-06-01T21:36:01.123456Z</c>.
    /// </summary>
    public static string FormatMicroseconds(DateTimeOffset value)
    {
        var utc = value.ToUniversalTime();
        var micro = new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
        return micro.ToString("yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Phoenix <c>parse_date/1</c>: <c>Date.from_iso8601/1</c> of the extended form
    /// <c>YYYY-MM-DD</c>; anything else is <see langword="null"/>.
    /// </summary>
    public static DateOnly? ParseDate(string? value)
    {
        return value is not null &&
               value.Length == 10 &&
               DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    [GeneratedRegex(
        @"^(?<date>[0-9]{4}-[0-9]{2}-[0-9]{2})[T ](?<hour>[0-9]{2}):(?<minute>[0-9]{2}):(?<second>[0-9]{2})(?:\.(?<fraction>[0-9]+))?(?<offset>Z|[+-](?<oh>[0-9]{2})(?::?(?<om>[0-9]{2}))?)\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Iso8601Pattern();
}
