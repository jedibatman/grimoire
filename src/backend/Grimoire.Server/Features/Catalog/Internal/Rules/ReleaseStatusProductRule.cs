using System.Globalization;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Release dates and status, ported from Phoenix <c>CardPresentation.release_date/1</c>
/// and <c>released?/2</c>, evaluated against the current UTC date at request time.
/// </summary>
internal sealed class ReleaseStatusProductRule : IProductRule
{
    /// <summary>
    /// A print's release date: its stored column, or, when that is empty, the payload's
    /// <c>released_at</c>. An Oracle concept has no column, so pass <c>null</c> and the
    /// payload decides.
    /// </summary>
    public static DateOnly? ReleaseDate(DateOnly? storedReleasedAt, ProviderPayload payload)
    {
        return storedReleasedAt ?? ParseIsoDate(payload.GetString("released_at"));
    }

    /// <summary>Released on or before <paramref name="today"/>; no date is a preview.</summary>
    public static bool IsReleased(DateOnly? releaseDate, DateOnly today)
    {
        return releaseDate is { } date && date <= today;
    }

    public static CatalogReleaseStatus Status(DateOnly? releaseDate, DateOnly today)
    {
        return IsReleased(releaseDate, today) ? CatalogReleaseStatus.Released : CatalogReleaseStatus.Preview;
    }

    /// <summary>
    /// Elixir <c>Date.from_iso8601/1</c> for the dates a catalog holds: exactly
    /// <c>YYYY-MM-DD</c> naming a real calendar date. Anything else, including the
    /// negative years Elixir also accepts but a <see cref="DateOnly"/> cannot hold, is no date.
    /// </summary>
    public static DateOnly? ParseIsoDate(string? value)
    {
        return value is { Length: 10 } &&
               DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }
}
