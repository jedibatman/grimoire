using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The date-only member of the published display formatting: the catalog's own date display
/// rule, so other features show calendar dates exactly as catalog reads do. Pure unit tests
/// of <see cref="ICatalogDisplayFormatting.FormatDate"/> on its Catalog implementation.
/// </summary>
public sealed class CatalogDisplayFormattingDateTests
{
    private static readonly CatalogDisplayFormatting Formatting = new();

    /// <summary>The date display rule's vectors, through the contract.</summary>
    [Theory]
    [InlineData(2010, 7, 16, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010")]
    [InlineData(2010, 7, 6, DisplayLocales.EnglishUnitedStates, "Jul 6, 2010")]
    [InlineData(2010, 7, 16, DisplayLocales.EnglishGreatBritain, "16 Jul 2010")]
    [InlineData(2025, 9, 6, DisplayLocales.EnglishGreatBritain, "6 Sep 2025")]
    public void DatesDisplayPerLocaleAsTheCatalogRuleDoes(int year, int month, int day, string locale, string expected)
    {
        var date = new DateOnly(year, month, day);

        Assert.Equal(expected, Formatting.FormatDate(date, locale));
        Assert.Equal(DateDisplayProductRule.Format(date, locale), Formatting.FormatDate(date, locale));
        Assert.Null(Formatting.FormatDate(null, locale));
    }

    /// <summary>Every month abbreviation, and the date part of a date-time display, match.</summary>
    [Fact]
    public void EveryMonthMatchesTheDatePartOfTheDateTimeDisplay()
    {
        foreach (var locale in new[] { DisplayLocales.EnglishUnitedStates, DisplayLocales.EnglishGreatBritain })
        {
            for (var month = 1; month <= 12; month++)
            {
                var date = new DateOnly(2026, month, 1);
                var instant = new DateTimeOffset(date.ToDateTime(new TimeOnly(15, 4)), TimeSpan.Zero);

                var display = Formatting.FormatDate(date, locale);

                Assert.Equal(DateDisplayProductRule.Format(date, locale), display);
                Assert.StartsWith(display + " ", Formatting.FormatDateTime(instant, locale), StringComparison.Ordinal);
            }
        }
    }
}
