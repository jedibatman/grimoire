using Grimoire.Server.Features.Catalog.Internal.DeckSupport;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Catalog.DeckSupport;

/// <summary>
/// The withheld-legality decision: stored legalities wait while no gameplay print is
/// released, or while the known catalog data date is on or before the earliest stored
/// release date among the released gameplay prints.
/// </summary>
public sealed class DeckLegalityReleaseTests
{
    private static readonly DateOnly Today = new(2026, 11, 24);
    private static readonly DateOnly FirstRelease = new(2026, 11, 20);

    [Theory]
    [InlineData(19, true)]
    [InlineData(20, true)]
    [InlineData(21, false)]
    public void TheDataDateMustPostdateTheFirstRelease(int dataDay, bool withheld)
    {
        Assert.Equal(withheld, DeckLegalityRelease.IsWithheld([Gameplay(FirstRelease)], new DateOnly(2026, 11, dataDay), Today));
    }

    [Fact]
    public void AnUnknownDataDateKeepsTheLegalitiesOfAReleasedCard()
    {
        Assert.False(DeckLegalityRelease.IsWithheld([Gameplay(FirstRelease)], null, Today));
    }

    [Fact]
    public void ARecentReprintDoesNotMoveTheFirstRelease()
    {
        DeckPrintRelease[] prints = [Gameplay(new DateOnly(2019, 5, 3)), Gameplay(FirstRelease)];

        Assert.False(DeckLegalityRelease.IsWithheld(prints, FirstRelease, Today));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoReleasedGameplayPrintWithholdsWhateverTheDataDate(bool dataDateKnown)
    {
        DeckPrintRelease[] prints =
        [
            Gameplay(new DateOnly(2027, 3, 5)),
            Gameplay(null),
            new(IsSpecial: true, new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 1)),
        ];
        DateOnly? dataDate = dataDateKnown ? Today : null;

        Assert.True(DeckLegalityRelease.IsWithheld(prints, dataDate, Today));
        Assert.True(DeckLegalityRelease.IsWithheld([], dataDate, Today));
    }

    [Fact]
    public void SpecialAndUnreleasedPrintsDoNotSetTheFirstRelease()
    {
        DeckPrintRelease[] prints =
        [
            new(IsSpecial: true, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1)),
            Gameplay(FirstRelease),
            Gameplay(new DateOnly(2026, 12, 1)),
        ];

        Assert.True(DeckLegalityRelease.IsWithheld(prints, new DateOnly(2026, 11, 10), Today));
        Assert.False(DeckLegalityRelease.IsWithheld(prints, new DateOnly(2026, 11, 21), Today));
    }

    [Fact]
    public void AReleasedPrintWithoutAStoredDateIsSkipped()
    {
        // Released by its payload date, but without a stored date it cannot date a first release.
        var undated = new DeckPrintRelease(IsSpecial: false, StoredReleasedAt: null, ReleaseDate: new DateOnly(2026, 1, 1));

        Assert.False(DeckLegalityRelease.IsWithheld([undated], new DateOnly(2026, 11, 1), Today));
        Assert.True(DeckLegalityRelease.IsWithheld([undated, Gameplay(FirstRelease)], FirstRelease, Today));
    }

    [Fact]
    public void ADataDateLaterThanTodayStillComparesWithTheFirstRelease()
    {
        Assert.False(DeckLegalityRelease.IsWithheld([Gameplay(FirstRelease)], Today.AddDays(3), Today));
        Assert.True(DeckLegalityRelease.IsWithheld([Gameplay(Today.AddDays(1))], Today.AddDays(3), Today));
    }

    [Fact]
    public void TheDataDateIsTheUtcCalendarDateOfTheSourceTime()
    {
        Assert.Null(DeckLegalityRelease.CatalogDataDate(null));
        Assert.Equal(
            new DateOnly(2026, 11, 21),
            DeckLegalityRelease.CatalogDataDate(new DateTimeOffset(2026, 11, 20, 20, 30, 0, TimeSpan.FromHours(-5))));
    }

    [Fact]
    public void APrintsFactsComeFromTheSpecialPrintAndReleaseRules()
    {
        var payload = ProviderPayload.Parse("""{"released_at": "2026-11-20", "type_line": "Creature"}""");

        Assert.Equal(
            new DeckPrintRelease(IsSpecial: false, StoredReleasedAt: null, ReleaseDate: FirstRelease),
            DeckPrintRelease.From(null, "normal", "expansion", "Gloamwood Trials", payload));
        Assert.True(DeckPrintRelease.From(FirstRelease, "normal", "memorabilia", "Gloamwood Trials", payload).IsSpecial);
        Assert.True(DeckPrintRelease.From(FirstRelease, "normal", "expansion", "Gloamwood Trials Art Series", payload).IsSpecial);
        Assert.Equal(
            new DateOnly(2026, 11, 1),
            DeckPrintRelease.From(new DateOnly(2026, 11, 1), "normal", "expansion", "Gloamwood Trials", payload).ReleaseDate);
    }

    private static DeckPrintRelease Gameplay(DateOnly? releasedAt)
    {
        return new DeckPrintRelease(IsSpecial: false, releasedAt, releasedAt);
    }
}
