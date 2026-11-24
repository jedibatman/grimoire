using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.DeckSupport;

/// <summary>One print as the withheld-legality decision reads it.</summary>
/// <param name="IsSpecial">True for a special print, which is never a gameplay print.</param>
/// <param name="StoredReleasedAt">The stored <c>released_at</c> column, which dates a first release.</param>
/// <param name="ReleaseDate">The release date the release rule reads: the column, else the payload's.</param>
internal readonly record struct DeckPrintRelease(bool IsSpecial, DateOnly? StoredReleasedAt, DateOnly? ReleaseDate)
{
    /// <summary>A print's facts from its stored columns and the payload fields the rules read.</summary>
    public static DeckPrintRelease From(
        DateOnly? storedReleasedAt,
        string? layout,
        string? setType,
        string? setName,
        ProviderPayload payload)
    {
        return new DeckPrintRelease(
            SpecialPrintProductRule.IsSpecial(payload, layout, setType, setName),
            storedReleasedAt,
            ReleaseStatusProductRule.ReleaseDate(storedReleasedAt, payload));
    }
}

/// <summary>
/// Whether a card's stored legalities wait for newer catalog data, as the card page decides
/// when it hides them. A card's gameplay prints are its base prints and variations, that is
/// every print the special-print rule does not mark special.
/// </summary>
internal static class DeckLegalityRelease
{
    /// <summary>
    /// True when the stored legalities may still be the provider's pre-release placeholders:
    /// no gameplay print is released on <paramref name="today"/>, or the catalog data date is
    /// known and falls on or before the earliest stored release date among the released
    /// gameplay prints. A released print without a stored date is skipped, so when none has
    /// one the stored legalities stand.
    /// </summary>
    public static bool IsWithheld(IEnumerable<DeckPrintRelease> prints, DateOnly? catalogDataDate, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(prints);

        var released = prints
            .Where(print => !print.IsSpecial && ReleaseStatusProductRule.IsReleased(print.ReleaseDate, today))
            .ToList();
        if (released.Count == 0)
        {
            return true;
        }

        if (catalogDataDate is not { } dataDate)
        {
            return false;
        }

        var firstRelease = released.Min(static print => print.StoredReleasedAt);
        return firstRelease is { } first && dataDate <= first;
    }

    /// <summary>The UTC calendar date of the catalog data time, or null when it is unknown.</summary>
    public static DateOnly? CatalogDataDate(DateTimeOffset? catalogDataAsOf)
    {
        return catalogDataAsOf is { } asOf ? DateOnly.FromDateTime(asOf.UtcDateTime) : null;
    }
}
