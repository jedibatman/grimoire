using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>Publishes <see cref="DisplayLocaleProductRule"/> as the Catalog display-locale contract.</summary>
internal sealed class DisplayLocaleResolver : IDisplayLocaleResolver
{
    public string Resolve(string? savedLocale, string? acceptLanguage)
    {
        return DisplayLocaleProductRule.Resolve(savedLocale, acceptLanguage);
    }
}
