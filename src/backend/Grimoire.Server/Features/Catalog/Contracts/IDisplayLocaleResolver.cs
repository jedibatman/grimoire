namespace Grimoire.Server.Features.Catalog.Contracts;

/// <summary>The display locales catalog presentation supports.</summary>
public static class DisplayLocales
{
    public const string EnglishUnitedStates = "en-US";
    public const string EnglishGreatBritain = "en-GB";
}

/// <summary>
/// Resolves the display locale for localized presentation fields: the saved account
/// locale when supported, then the request's Accept-Language header, then en-US.
/// </summary>
public interface IDisplayLocaleResolver
{
    /// <returns><see cref="DisplayLocales.EnglishUnitedStates"/> or <see cref="DisplayLocales.EnglishGreatBritain"/>.</returns>
    string Resolve(string? savedLocale, string? acceptLanguage);
}
