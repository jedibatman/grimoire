using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Tests.Catalog;

/// <summary>
/// The Catalog display-locale rule against Phoenix <c>Grimoire.Localization</c>, tested
/// through the published <see cref="IDisplayLocaleResolver"/> contract. Phoenix has no
/// direct unit tests for the rule; the first cases port the locale assertions from its
/// controller and authentication tests, and the rest pin each branch of the Elixir code.
/// </summary>
public sealed class DisplayLocaleResolverTests
{
    private const string US = DisplayLocales.EnglishUnitedStates;
    private const string GB = DisplayLocales.EnglishGreatBritain;

    private static readonly IDisplayLocaleResolver Resolver = CreateResolver();

    [Fact]
    public void TheContractHasExactlyOneImplementation()
    {
        Assert.Equal("DisplayLocaleResolver", Resolver.GetType().Name);
    }

    [Theory]
    // card_controller_test and catalog_controller_test: the saved locale beats the header.
    [InlineData("en-GB", "en-US,en;q=0.9", GB)]
    // user_auth_test: a blank saved locale falls through to the header.
    [InlineData(null, "en-GB,en;q=0.9", GB)]
    [InlineData(null, "en-US,en;q=0.9", US)]
    // accounts_test: fr-FR is not a supported locale.
    [InlineData("fr-FR", null, US)]
    public void PortsThePhoenixLocaleCases(string? saved, string? acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(saved, acceptLanguage));
    }

    [Theory]
    [InlineData("en-US", "en-GB", US)]
    [InlineData("en-gb", null, GB)]
    [InlineData("EN-US", "en-GB", US)]
    [InlineData("  en_GB\t", null, GB)]
    [InlineData("en_us", "en-GB", US)]
    [InlineData("\u00A0en-GB\u3000", null, GB)]
    // Not supported: the header decides.
    [InlineData("en", "en-GB", GB)]
    [InlineData("en-AU", "fr", US)]
    [InlineData("en-GB-oxendict", "en-NZ", GB)]
    [InlineData("en-GB-oxendict", null, US)]
    [InlineData("", "en-GB", GB)]
    [InlineData("fr-FR", "en-GB", GB)]
    [InlineData("\u200Ben-GB", null, US)]
    public void UsesTheSavedLocaleOnlyWhenItNormalizesToASupportedLocale(
        string? saved,
        string? acceptLanguage,
        string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(saved, acceptLanguage));
    }

    [Theory]
    [InlineData(null, US)]
    [InlineData("", US)]
    [InlineData(" ", US)]
    [InlineData(",,", US)]
    [InlineData("*", US)]
    [InlineData("fr-FR, de", US)]
    [InlineData("en-GB", GB)]
    [InlineData("en-US", US)]
    [InlineData("en", US)]
    [InlineData("EN", US)]
    [InlineData(" en ", US)]
    [InlineData("en_GB", GB)]
    [InlineData(",,en-GB", GB)]
    [InlineData("fr-FR, en-AU;q=0.8", GB)]
    [InlineData("*, en-GB;q=0.1", GB)]
    public void ResolvesTheHeaderWhenNoSavedLocaleApplies(string? acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(null, acceptLanguage));
    }

    [Theory]
    [InlineData("en-GB", GB)]
    [InlineData("en-IE", GB)]
    [InlineData("en-AU", GB)]
    [InlineData("en-NZ", GB)]
    [InlineData("en-ZA", GB)]
    [InlineData("en-au", GB)]
    [InlineData("EN-nz", GB)]
    [InlineData("en-AU-variant", GB)]
    [InlineData("en-CA", US)]
    [InlineData("en-IN", US)]
    [InlineData("en-001", US)]
    [InlineData("en-", US)]
    // Phoenix takes the second hyphen piece, so a script subtag hides the region.
    [InlineData("en-Latn-GB", US)]
    // Elixir String.upcase maps the dotless i to I, as ToUpperInvariant does.
    [InlineData("en-\u0131e", GB)]
    public void MapsEnglishRegionsLikePhoenix(string acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(null, acceptLanguage));
    }

    [Theory]
    [InlineData("en-US;q=0.5, en-GB", GB)]
    [InlineData("en-US;q=0.8, en-GB;q=0.9", GB)]
    [InlineData("en-GB;q=0.9, en-US", US)]
    // Equal weights keep header order.
    [InlineData("en-GB;q=0.7, en-US;q=0.7", GB)]
    [InlineData("en-US;q=0.7, en-GB;q=0.7", US)]
    [InlineData("en-AU, en-US", GB)]
    [InlineData("en-US, en-AU", US)]
    // A zero weight is still a candidate.
    [InlineData("fr, en-GB;q=0", GB)]
    [InlineData("en-US;q=-1, en-GB;q=0", GB)]
    public void SortsRangesByWeightStably(string acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(null, acceptLanguage));
    }

    [Theory]
    // Float.parse takes the longest numeric prefix.
    [InlineData("en-US;q=0.5junk, en-GB;q=0.4", US)]
    [InlineData("en-US;q=1e-1, en-GB;q=0.05", US)]
    [InlineData("en-US;q=1E0, en-GB;q=0.9", US)]
    [InlineData("en-US;q=+0.6, en-GB;q=0.5", US)]
    [InlineData("en-US;q=1., en-GB;q=0.9", US)]
    [InlineData("en-US;q=0.95e, en-GB;q=0.9", US)]
    [InlineData("en-US;q=007, en-GB;q=6", US)]
    // No numeric prefix, or an overflow, weighs 0.0.
    [InlineData("en-US;q=abc, en-GB;q=0.1", GB)]
    [InlineData("en-US;q=.5, en-GB;q=0.1", GB)]
    [InlineData("en-US;q=, en-GB;q=0.1", GB)]
    [InlineData("en-US;q= 0.9, en-GB;q=0.1", GB)]
    [InlineData("en-US;q=1e400, en-GB;q=0.001", GB)]
    [InlineData("en-US;q=Infinity, en-GB;q=0.001", GB)]
    [InlineData("en-US;q=NaN, en-GB;q=0.001", GB)]
    [InlineData("en-US;q=\u0663, en-GB;q=0.001", GB)]
    // A malformed weight is still a candidate.
    [InlineData("en-GB;q=abc, fr", GB)]
    // Target-only: Phoenix raises CaseClauseError on two ;q= separators.
    [InlineData("en-US;q=0.9;q=0.8, en-GB;q=0.1", GB)]
    public void ParsesWeightsLikeElixirFloatParse(string acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(null, acceptLanguage));
    }

    [Theory]
    // Only the exact ";q=" splits, so other spellings stay in the tag at weight 1.0 and
    // the region piece is no longer a bare region.
    [InlineData("en-GB; q=0.5", US)]
    [InlineData("en-GB;Q=0.5", US)]
    [InlineData("en-GB ;q=0.5", GB)]
    [InlineData("en-AU ;q=0.5", US)]
    [InlineData("en-GB;level=1;q=0.5, en-US;q=0.6", US)]
    [InlineData("en-US;q=0.5, en-GB; q=0.1", US)]
    // Only the hyphenated form takes the region path; en_GB is caught by normalization.
    [InlineData("en_AU", US)]
    [InlineData("en_AU, en-GB;q=0.1", GB)]
    // Elixir trims Unicode White_Space only.
    [InlineData("\u00A0en-GB\u2028", GB)]
    [InlineData("\u200Ben-GB", US)]
    [InlineData("\u200Ben-US, en-GB;q=0.1", GB)]
    [InlineData("\uFEFFen-US, en-GB;q=0.1", GB)]
    public void KeepsPhoenixParsingQuirks(string acceptLanguage, string expected)
    {
        Assert.Equal(expected, Resolver.Resolve(null, acceptLanguage));
    }

    private static IDisplayLocaleResolver CreateResolver()
    {
        var implementation = typeof(Program).Assembly
            .GetTypes()
            .Single(static type =>
                type is { IsClass: true, IsAbstract: false } &&
                typeof(IDisplayLocaleResolver).IsAssignableFrom(type));

        return (IDisplayLocaleResolver)Activator.CreateInstance(implementation)!;
    }
}
