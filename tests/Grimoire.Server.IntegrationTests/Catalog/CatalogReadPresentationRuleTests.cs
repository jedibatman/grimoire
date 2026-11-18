using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.IntegrationTests.Catalog;

/// <summary>
/// The presentation rules of the ADDED <c>Catalog Card Presentation Semantics</c>
/// requirement and the filter-option rules (design Decisions 4 and 5). Pure unit tests.
/// </summary>
public sealed class CatalogReadPresentationRuleTests
{
    private static readonly DateOnly Today = new(2026, 11, 17);

    private static ProviderPayload Payload(string json) => ProviderPayload.Parse(json);

    [Fact]
    public void APrintReleasedTodayIsReleasedAndTomorrowIsAPreview()
    {
        Assert.True(ReleaseStatusProductRule.IsReleased(Today, Today));
        Assert.Equal(CatalogReleaseStatus.Released, ReleaseStatusProductRule.Status(Today, Today));
        Assert.Equal(CatalogReleaseStatus.Released, ReleaseStatusProductRule.Status(Today.AddDays(-1), Today));
        Assert.False(ReleaseStatusProductRule.IsReleased(Today.AddDays(1), Today));
        Assert.Equal(CatalogReleaseStatus.Preview, ReleaseStatusProductRule.Status(Today.AddDays(1), Today));
        Assert.Equal(CatalogReleaseStatus.Preview, ReleaseStatusProductRule.Status(null, Today));
    }

    [Fact]
    public void TheReleaseDatePrefersTheStoredColumnOverTheProviderDate()
    {
        var payload = Payload("""{"released_at":"2027-03-05"}""");

        Assert.Equal(new DateOnly(2025, 9, 26), ReleaseStatusProductRule.ReleaseDate(new DateOnly(2025, 9, 26), payload));
        Assert.Equal(new DateOnly(2027, 3, 5), ReleaseStatusProductRule.ReleaseDate(null, payload));
        Assert.Null(ReleaseStatusProductRule.ReleaseDate(null, Payload("""{"released_at":5}""")));
    }

    [Theory]
    [InlineData("2025-09-26", true)]
    [InlineData("2024-02-29", true)]
    [InlineData("2025-02-29", false)]
    [InlineData("2025-9-26", false)]
    [InlineData("2025-09-26T00:00:00Z", false)]
    [InlineData(" 2025-09-26", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ProviderDatesParseOnlyAsStrictIsoDates(string? value, bool parses)
    {
        Assert.Equal(parses, ReleaseStatusProductRule.ParseIsoDate(value) is not null);
    }

    [Theory]
    [InlineData("nonfoil", "Nonfoil")]
    [InlineData("extended_art", "Extended Art")]
    [InlineData("SHOWCASE", "Showcase")]
    [InlineData("rainbow_FOIL  promo", "Rainbow Foil Promo")]
    [InlineData("_leading__double_", "Leading Double")]
    public void HumanizingSplitsOnUnderscoresAndWhitespaceAndCapitalizes(string value, string expected)
    {
        Assert.Equal(expected, TreatmentLabelProductRule.Humanize(value));
    }

    [Fact]
    public void APrintWithSeveralTreatmentsGetsOrderedDistinctLabels()
    {
        var payload = Payload("""
            {"promo_types":["boosterfun","stamped"],"frame_effects":["showcase","legendary"],
             "finishes":["nonfoil","foil"],"layout":"adventure"}
            """);

        Assert.Equal(["Boosterfun", "Showcase", "Nonfoil / Foil", "Adventure"], TreatmentLabelProductRule.Labels(payload));
    }

    [Fact]
    public void TreatmentLabelsDropDuplicatesAndOrdinaryLayouts()
    {
        Assert.Equal(["Foil"], TreatmentLabelProductRule.Labels(Payload("""{"promo_types":["foil"],"finishes":["foil","foil"],"layout":"normal"}""")));
        Assert.Equal(["Etched"], TreatmentLabelProductRule.Labels(Payload("""{"finishes":["etched"],"layout":"transform"}""")));
        Assert.Equal(["Token"], TreatmentLabelProductRule.Labels(Payload("""{"finishes":[],"layout":"token"}""")));
        Assert.Empty(TreatmentLabelProductRule.Labels(Payload("""{"finishes":["foil",5]}""")));
        Assert.Empty(TreatmentLabelProductRule.Labels(Payload("{}")));
    }

    [Fact]
    public void AvailableFinishesComeFromStoredFlagsElseProviderData()
    {
        var payload = Payload("""{"finishes":["etched"],"foil":true,"nonfoil":false}""");

        Assert.Equal(["nonfoil", "etched"], FinishPriceProductRule.AvailableFinishes(true, false, true, payload));
        Assert.Equal(["foil", "etched"], FinishPriceProductRule.AvailableFinishes(false, false, false, payload));
        Assert.Empty(FinishPriceProductRule.AvailableFinishes(false, false, false, Payload("{}")));
    }

    [Fact]
    public void RawPricesAreStoredValuesElseProviderPrices()
    {
        var payload = Payload("""{"prices":{"usd":"1.50","usd_foil":null,"eur":"oops","tix":0.02}}""");

        var stored = FinishPriceProductRule.MarketPrices(new StoredPrices(null, null, null, null, null, 0.03m), payload);
        Assert.Equal(new CatalogPrices(null, null, null, null, null, 0.03m), stored);

        var provider = FinishPriceProductRule.MarketPrices(new StoredPrices(null, null, null, null, null, null), payload);
        Assert.Equal(1.50m, provider.Usd);
        Assert.Null(provider.UsdFoil);
        Assert.Null(provider.Eur);
        Assert.Equal(0.02m, provider.Tix);
    }

    [Fact]
    public void ProviderDecimalsKeepTheirScale()
    {
        var parsed = FinishPriceProductRule.ParseDecimal(JsonElement.Parse("\"0.20\""));

        Assert.Equal("0.20", parsed!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Null(FinishPriceProductRule.ParseDecimal(JsonElement.Parse("\"n/a\"")));
        Assert.Null(FinishPriceProductRule.ParseDecimal(JsonElement.Parse("true")));
        Assert.Null(FinishPriceProductRule.ParseDecimal(null));
    }

    [Fact]
    public void OnlyEurPricesForAUsEnglishReaderDisplayEuros()
    {
        var prices = new CatalogPrices(null, null, null, 0.35m, 1.20m, null);

        var display = PriceDisplayProductRule.Display(prices, DisplayLocales.EnglishUnitedStates);

        Assert.Equal(new CatalogPricesDisplay(Eur: "€0.35", EurFoil: "€1.20"), display);
        var wire = CatalogReadTestHost.Wire(display);
        Assert.False(wire.TryGetProperty("usd", out _));
        Assert.False(wire.TryGetProperty("tix", out _));
        Assert.Equal(new CatalogPrices(null, null, null, 0.35m, 1.20m, null), prices);
    }

    [Fact]
    public void ABritishEnglishReaderSeesOnlyEurosForADualPricedPrint()
    {
        var prices = new CatalogPrices(0.25m, 1.10m, null, 0.20m, null, 0.03m);

        Assert.Equal(new CatalogPricesDisplay(Eur: "€0.20"), PriceDisplayProductRule.Display(prices, DisplayLocales.EnglishGreatBritain));
        Assert.Equal(new CatalogPricesDisplay(Usd: "$0.25", UsdFoil: "$1.10"), PriceDisplayProductRule.Display(prices, DisplayLocales.EnglishUnitedStates));
        Assert.Equal(
            new CatalogPricesDisplay(Usd: "US$0.25"),
            PriceDisplayProductRule.Display(new CatalogPrices(0.25m, null, null, null, null, null), DisplayLocales.EnglishGreatBritain));
    }

    [Fact]
    public void NoUsdOrEurPriceDisplaysAnEmptyObject()
    {
        var display = PriceDisplayProductRule.Display(new CatalogPrices(null, null, null, null, null, 0.03m), DisplayLocales.EnglishUnitedStates);

        Assert.Equal(new CatalogPricesDisplay(), display);
        Assert.Equal("{}", CatalogReadTestHost.Wire(display).GetRawText());
    }

    [Theory]
    [InlineData("0.005", "$0.01")]
    [InlineData("0.004", "$0.00")]
    [InlineData("2.675", "$2.68")]
    [InlineData("1234.5", "$1,234.50")]
    [InlineData("1234567.891", "$1,234,567.89")]
    [InlineData("999.995", "$1,000.00")]
    [InlineData("-1.5", "$-1.50")]
    [InlineData("0", "$0.00")]
    public void PricesRoundHalfUpWithThousandsSeparators(string value, string expected)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, PriceDisplayProductRule.Format(amount, "USD", DisplayLocales.EnglishUnitedStates));
    }

    [Theory]
    [InlineData(2010, 7, 16, DisplayLocales.EnglishUnitedStates, "Jul 16, 2010")]
    [InlineData(2010, 7, 6, DisplayLocales.EnglishUnitedStates, "Jul 6, 2010")]
    [InlineData(2010, 7, 16, DisplayLocales.EnglishGreatBritain, "16 Jul 2010")]
    [InlineData(2025, 9, 6, DisplayLocales.EnglishGreatBritain, "6 Sep 2025")]
    public void DatesDisplayPerLocaleWithoutPaddingTheDay(int year, int month, int day, string locale, string expected)
    {
        Assert.Equal(expected, DateDisplayProductRule.Format(new DateOnly(year, month, day), locale));
        Assert.Null(DateDisplayProductRule.Format(null, locale));
    }

    [Fact]
    public void LegalitiesListThirteenFormatsAndAnAbsentFormatIsNotLegal()
    {
        var rows = LegalityProductRule.Rows(Payload("""
            {"legalities":{"standard":"legal","vintage":"restricted","legacy":"banned","modern":"suspended_for_review","pauper":7}}
            """));

        Assert.Equal(
            ["standard", "alchemy", "pioneer", "historic", "modern", "brawl", "legacy", "timeless", "vintage", "pauper", "commander", "penny", "oathbreaker"],
            rows.Select(static row => row.Key));
        Assert.Equal(
            ["Standard", "Alchemy", "Pioneer", "Historic", "Modern", "Brawl", "Legacy", "Timeless", "Vintage", "Pauper", "Commander", "Penny", "Oathbreaker"],
            rows.Select(static row => row.Label));
        Assert.Equal(new CatalogLegalityRow("oathbreaker", "Oathbreaker", "not_legal", "Not legal"), rows[^1]);
        Assert.Equal(new CatalogLegalityRow("standard", "Standard", "legal", "Legal"), rows[0]);
        Assert.Equal("Restricted", rows[8].DisplayStatus);
        Assert.Equal("Banned", rows[6].DisplayStatus);
        Assert.Equal("Suspended For Review", rows[4].DisplayStatus);
        Assert.Equal("not_legal", rows[9].Status);
        Assert.All(LegalityProductRule.Rows(Payload("{}")), static row => Assert.Equal("Not legal", row.DisplayStatus));
    }

    [Fact]
    public void AKnownSymbolCarriesItsMetadataAndAnUnknownOneTheDefaults()
    {
        var white = Assert.IsType<CatalogKnownSymbolToken>(SymbolProductRule.Token("{W}"));
        Assert.Equal("one white mana", white.English);
        Assert.Equal(["W"], white.Colors);
        Assert.Equal("https://svgs.scryfall.io/card-symbols/W.svg", white.SvgUri);

        var unknown = SymbolProductRule.Token("{QQ}");
        Assert.IsNotType<CatalogKnownSymbolToken>(unknown);
        Assert.Equal(new CatalogSymbolToken("{QQ}", null, "{QQ}", true, null), unknown);
    }

    [Fact]
    public void ManaCostsTokenizeOnBraceDelimitedSymbols()
    {
        Assert.Equal(["{2}", "{W/U}", "{QQ}"], SymbolProductRule.ManaSymbols("{2}{W/U}{QQ}").Select(static token => token.Symbol));
        Assert.Empty(SymbolProductRule.ManaSymbols(null));
        Assert.Empty(SymbolProductRule.ManaSymbols(""));
    }

    [Fact]
    public void InlineSegmentsSplitTextAroundSymbolsAndTreatAnyBracePieceAsASymbol()
    {
        var segments = SymbolProductRule.InlineSegments("{T}: Add {C}{QQ}. Pay {2 life");

        Assert.Equal(
            [
                (CatalogOracleTextSegmentKind.Symbol, (string?)null, "{T}"),
                (CatalogOracleTextSegmentKind.Text, ": Add ", null),
                (CatalogOracleTextSegmentKind.Symbol, null, "{C}"),
                (CatalogOracleTextSegmentKind.Symbol, null, "{QQ}"),
                (CatalogOracleTextSegmentKind.Text, ". Pay {2 life", null)
            ],
            segments.Select(static segment => (segment.Kind, segment.Text, segment.Token?.Symbol)));

        var unclosed = Assert.Single(SymbolProductRule.InlineSegments("{oops"));
        Assert.Equal(CatalogOracleTextSegmentKind.Symbol, unclosed.Kind);
        Assert.Equal(new CatalogSymbolToken("{oops", null, "{oops", true, null), unclosed.Token);
    }

    [Fact]
    public void AnEmptyColorIdentityIsTheColorlessSymbol()
    {
        Assert.Equal(["{C}"], SymbolProductRule.ColorIdentitySymbols([]).Select(static token => token.Symbol));
        Assert.Equal(["{W}", "{U}"], SymbolProductRule.ColorIdentitySymbols(["W", "U"]).Select(static token => token.Symbol));
    }

    [Fact]
    public void OracleTextWithSymbolsAndBlankLinesKeepsInteriorBlanksOnly()
    {
        const string Text = "\n \n{T}: Add {C}.\n\n{QQ} Draw a card.\n\t\n";

        var lines = OracleTextProductRule.Lines(Text);

        Assert.Equal(3, lines.Count);
        Assert.False(lines[0].Blank);
        Assert.Equal("{T}: Add {C}.", lines[0].Text);
        var tap = Assert.IsType<CatalogKnownSymbolToken>(lines[0].Segments[0].Token);
        Assert.Equal("tap this permanent", tap.English);
        Assert.True(lines[1].Blank);
        Assert.Empty(lines[1].Segments);
        Assert.Equal(new CatalogSymbolToken("{QQ}", null, "{QQ}", true, null), lines[2].Segments[0].Token);
        Assert.Equal([lines[0].Segments, lines[1].Segments, lines[2].Segments], OracleTextProductRule.Segments(lines));

        Assert.Equal(" \n{T}: Add {C}.\n{QQ} Draw a card.\n\t", OracleTextProductRule.Scalar(Text));
        Assert.Empty(OracleTextProductRule.Lines(null));
        Assert.Equal(string.Empty, OracleTextProductRule.Scalar(null));
    }

    [Fact]
    public void AFaceTakesEachMissingFieldFromTheCard()
    {
        var faces = CardFaceProductRule.Faces(Payload("""
            {"name":"Fire // Ice","mana_cost":"{1}{R}","type_line":"Instant","oracle_text":"card text",
             "image_uris":{"small":"card-small","normal":"card-normal"},
             "card_faces":[{"name":"Fire","mana_cost":"","oracle_text":null},{"type_line":"Sorcery","image_uris":{"large":"face-large"}}]}
            """));

        Assert.Equal(2, faces.Count);
        Assert.Equal(("Fire", "", "Instant", "card text"), (faces[0].Name, faces[0].ManaCost, faces[0].TypeLine, faces[0].OracleText));
        Assert.Empty(faces[0].ManaSymbols);
        Assert.Equal(("Fire // Ice", "{1}{R}", "Sorcery"), (faces[1].Name, faces[1].ManaCost, faces[1].TypeLine));
        Assert.Equal(1, faces[1].Index);

        // Face image data first, each source trying its preferred sizes in order.
        Assert.Equal(("card-normal", "card-normal", "card-small"), (faces[0].ImageUri, faces[0].ModalImageUri, faces[0].ThumbnailUri));
        Assert.Equal(("face-large", "face-large", "face-large"), (faces[1].ImageUri, faces[1].ModalImageUri, faces[1].ThumbnailUri));
    }

    [Fact]
    public void ACardWithoutFacesIsItsOwnSingleFace()
    {
        var face = Assert.Single(CardFaceProductRule.Faces(Payload("""{"name":"Bolt","card_faces":[]}""")));

        Assert.Equal((0, "Bolt"), (face.Index, face.Name));
        Assert.Equal(string.Empty, Assert.Single(CardFaceProductRule.Faces(Payload("{}"))).Name);
    }

    [Theory]
    [InlineData("Thumbnail", "s")]
    [InlineData("Standard", "n")]
    [InlineData("Enlarged", "l")]
    public void ImageSizesTryTheirPreferredOrder(string size, string expected)
    {
        Assert.Equal(expected, CardFaceProductRule.ImageUri(Enum.Parse<CatalogImageSize>(size), Payload("""{"image_uris":{"small":"s","normal":"n","large":"l"}}""")));
    }

    [Fact]
    public void ImageSizesFallBackThroughTheOtherSizes()
    {
        var onlySmall = Payload("""{"image_uris":{"small":"s"}}""");
        var onlyLarge = Payload("""{"image_uris":{"large":"l","normal":null}}""");

        Assert.Equal("s", CardFaceProductRule.ImageUri(CatalogImageSize.Enlarged, onlySmall));
        Assert.Equal("l", CardFaceProductRule.ImageUri(CatalogImageSize.Standard, onlyLarge));
        Assert.Equal("l", CardFaceProductRule.ImageUri(CatalogImageSize.Thumbnail, onlyLarge, onlySmall));
    }

    [Fact]
    public void APrintWithNoImageAtAnySizeHasNullImages()
    {
        var face = Assert.Single(CardFaceProductRule.Faces(Payload("""{"name":"Lost","image_uris":{"png":"p"}}""")));

        Assert.Null(face.ImageUri);
        Assert.Null(face.ModalImageUri);
        Assert.Null(face.ThumbnailUri);
        foreach (var size in Enum.GetValues<CatalogImageSize>())
        {
            Assert.Null(CardFaceProductRule.ImageUri(size, Payload("{}"), Payload("""{"image_uris":null}""")));
        }
    }

    [Fact]
    public void PurchaseLinksAreTheStoredStringsOrAnEmptyObject()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["tcgplayer"] = "https://t.example", ["cardmarket"] = "https://c.example" },
            CatalogPresenter.PurchaseLinks(Payload("""{"purchase_uris":{"tcgplayer":"https://t.example","cardmarket":"https://c.example"}}""")));
        Assert.Empty(CatalogPresenter.PurchaseLinks(Payload("""{"purchase_uris":null}""")));
        Assert.Empty(CatalogPresenter.PurchaseLinks(Payload("{}")));
    }

    [Fact]
    public void RaritiesSortByRankThenBinaryOrder()
    {
        Assert.Equal(
            ["common", "uncommon", "rare", "mythic", "special", "alpha", "bonus"],
            FilterOptionProductRule.SortRarities(["bonus", "mythic", "special", "common", "alpha", "rare", "uncommon"]));
    }

    [Fact]
    public void TopLevelTypesAreCapitalizedWordsBeforeTheEmDash()
    {
        Assert.Equal(
            ["Artifact", "Basic", "Card", "Creature", "Instant", "Land", "Legendary", "Plane", "Sorcery", "Token"],
            FilterOptionProductRule.TopLevelTypes(
            [
                "Legendary Creature — Elf Druid",
                "Token Artifact — Treasure",
                "Basic Land — Forest",
                null,
                "Instant // Sorcery",
                "Creature — Human",
                "Card",
                "ARTIFACT Creature",
                "Plane — Dominaria"
            ]));
        Assert.Equal(["Card"], FilterOptionProductRule.TypesOf("Card"));
        Assert.Empty(FilterOptionProductRule.TypesOf("ARTIFACT"));
    }
}
