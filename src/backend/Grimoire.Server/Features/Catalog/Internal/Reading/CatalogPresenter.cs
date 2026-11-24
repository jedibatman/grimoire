using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Reading;

/// <summary>An Oracle concept row with its parsed payload.</summary>
internal sealed class LoadedOracleCard(CatalogOracleCardRow row)
{
    public CatalogOracleCardRow Row { get; } = row ?? throw new ArgumentNullException(nameof(row));

    public ProviderPayload Payload { get; } = ProviderPayload.Parse(row.Payload);
}

/// <summary>A print row with its parsed payload and the facts its ordering reads.</summary>
internal sealed class LoadedPrint
{
    public LoadedPrint(CatalogPrintRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        Row = row;
        Payload = ProviderPayload.Parse(row.Payload);
        IsSpecial = SpecialPrintProductRule.IsSpecial(Payload, row.Layout, row.SetType, row.SetName);
        Facts = new PrintOrderFacts(
            row.Id,
            IsSpecial,
            row.IsStandardFamilyPrint,
            row.ReleasedAt,
            row.StandardReleaseRootCode,
            row.SetCode,
            row.CollectorNumber,
            row.IsVariation,
            row.VariationOfPrintId,
            row.VariationRootPrintId);
    }

    public CatalogPrintRow Row { get; }

    public ProviderPayload Payload { get; }

    /// <summary>The full special-print rule, which also decides the reported flag.</summary>
    public bool IsSpecial { get; }

    public PrintOrderFacts Facts { get; }

    /// <summary>Selects <see cref="Facts"/>, for the ordering rules.</summary>
    public static PrintOrderFacts FactsOf(LoadedPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);
        return print.Facts;
    }
}

/// <summary>
/// Builds the wire representations from loaded rows, field by field, for one request's
/// date and display locale.
/// </summary>
internal sealed class CatalogPresenter(DateOnly today, string displayLocale)
{
    public DateOnly Today { get; } = today;

    public string DisplayLocale { get; } = displayLocale ?? throw new ArgumentNullException(nameof(displayLocale));

    /// <summary>
    /// One search result. Images, the Scryfall link, and the release date come
    /// from the displayed print, or from the concept when it has none; the card text comes
    /// from the concept.
    /// </summary>
    public CatalogOracleCardSummary Summary(LoadedOracleCard card, LoadedPrint? displayPrint)
    {
        ArgumentNullException.ThrowIfNull(card);

        var concept = Concept(card);
        var displayPayload = displayPrint?.Payload ?? card.Payload;
        var displayFront = CardFaceProductRule.Faces(displayPayload)[0];
        var releaseDate = displayPrint is null
            ? ReleaseStatusProductRule.ReleaseDate(null, card.Payload)
            : ReleaseStatusProductRule.ReleaseDate(displayPrint.Row.ReleasedAt, displayPrint.Payload);

        return new CatalogOracleCardSummary
        {
            Id = card.Row.Id,
            Name = card.Row.Name,
            FaceNames = card.Row.FaceNames,
            PrintCount = card.Row.PrintCount,
            StandardFamilyPrintCount = card.Row.StandardFamilyPrintCount,
            FeaturedPrintId = card.Row.FeaturedPrintId,
            DisplayPrintId = displayPrint?.Row.Id,
            DisplayPrint = displayPrint is null ? null : Print(displayPrint),
            ImageUri = displayFront.ImageUri,
            ThumbnailUri = displayFront.ThumbnailUri,
            ScryfallUri = displayPayload.GetString("scryfall_uri"),
            ManaCost = concept.Front.ManaCost,
            ManaSymbols = concept.Front.ManaSymbols,
            TypeLine = concept.Front.TypeLine,
            OracleText = OracleTextProductRule.Scalar(concept.Front.OracleText),
            OracleTextSegments = concept.Front.OracleTextSegments,
            OracleTextLines = concept.Front.OracleTextLines,
            Keywords = card.Payload.GetStrings("keywords"),
            ColorIdentity = concept.ColorIdentity,
            ColorIdentitySymbols = SymbolProductRule.ColorIdentitySymbols(concept.ColorIdentity),
            ReleasedAt = releaseDate,
            ReleasedAtDisplay = DateDisplayProductRule.Format(releaseDate, DisplayLocale),
            IsReleased = ReleaseStatusProductRule.IsReleased(releaseDate, Today),
            ReleaseStatus = ReleaseStatusProductRule.Status(releaseDate, Today),
            FaceCount = concept.Faces.Count,
            CardFaces = concept.Faces
        };
    }

    /// <summary>
    /// Oracle-card detail: everything from the concept, whose release date is
    /// its stored provider data, which import copies from the featured print, plus the
    /// catalog data date (<paramref name="catalogDataAsOf"/>, a UTC instant or <c>null</c>).
    /// </summary>
    public CatalogOracleCardDetail Detail(LoadedOracleCard card, DateTimeOffset? catalogDataAsOf)
    {
        ArgumentNullException.ThrowIfNull(card);

        var concept = Concept(card);
        var releaseDate = ReleaseStatusProductRule.ReleaseDate(null, card.Payload);

        return new CatalogOracleCardDetail
        {
            Id = card.Row.Id,
            Name = card.Row.Name,
            FaceNames = card.Row.FaceNames,
            PrintCount = card.Row.PrintCount,
            StandardFamilyPrintCount = card.Row.StandardFamilyPrintCount,
            FeaturedPrintId = card.Row.FeaturedPrintId,
            ImageUri = concept.Front.ImageUri,
            ThumbnailUri = concept.Front.ThumbnailUri,
            ScryfallUri = card.Payload.GetString("scryfall_uri"),
            ManaCost = concept.Front.ManaCost,
            ManaSymbols = concept.Front.ManaSymbols,
            TypeLine = concept.Front.TypeLine,
            OracleText = OracleTextProductRule.Scalar(concept.Front.OracleText),
            OracleTextSegments = concept.Front.OracleTextSegments,
            OracleTextLines = concept.Front.OracleTextLines,
            Keywords = card.Payload.GetStrings("keywords"),
            ColorIdentity = concept.ColorIdentity,
            ColorIdentitySymbols = SymbolProductRule.ColorIdentitySymbols(concept.ColorIdentity),
            ReleasedAt = releaseDate,
            ReleasedAtDisplay = DateDisplayProductRule.Format(releaseDate, DisplayLocale),
            IsReleased = ReleaseStatusProductRule.IsReleased(releaseDate, Today),
            ReleaseStatus = ReleaseStatusProductRule.Status(releaseDate, Today),
            Legalities = LegalityProductRule.Rows(card.Payload),
            FaceCount = concept.Faces.Count,
            CardFaces = concept.Faces,
            Payload = card.Payload.Root,
            CatalogDataAsOf = catalogDataAsOf,
            CatalogDataAsOfDisplay = DateDisplayProductRule.Format(
                catalogDataAsOf is { } asOf ? DateOnly.FromDateTime(asOf.UtcDateTime) : null,
                DisplayLocale)
        };
    }

    /// <summary>Grouped prints: families nest variations under their base print.</summary>
    public CatalogGroupedPrints Grouped(CatalogOracleCardRow card, IEnumerable<LoadedPrint> prints)
    {
        ArgumentNullException.ThrowIfNull(card);

        var grouped = DisplayPrintProductRule.Group(prints, LoadedPrint.FactsOf, Today);
        return new CatalogGroupedPrints(
            card.Id,
            card.FeaturedPrintId,
            [.. grouped.Families.Select(family => new CatalogPrintFamily(
                family.RootPrintId,
                Print(family.BasePrint),
                [.. family.Variations.Select(Print)]))],
            [.. grouped.SpecialPrints.Select(Print)]);
    }

    /// <summary>The print representation.</summary>
    public CatalogPrint Print(LoadedPrint print)
    {
        ArgumentNullException.ThrowIfNull(print);

        var row = print.Row;
        var faces = CardFaceProductRule.Faces(print.Payload);
        var releaseDate = ReleaseStatusProductRule.ReleaseDate(row.ReleasedAt, print.Payload);
        var prices = Prices(print);

        return new CatalogPrint
        {
            Id = row.Id,
            OracleCardId = row.OracleCardId,
            Name = row.Name,
            FaceNames = row.FaceNames,
            SetCode = row.SetCode,
            SetName = row.SetName,
            CollectorNumber = row.CollectorNumber,
            ReleasedAt = row.ReleasedAt,
            ReleasedAtDisplay = DateDisplayProductRule.Format(row.ReleasedAt, DisplayLocale),
            SetType = row.SetType,
            ParentSetCode = row.ParentSetCode,
            StandardReleaseRootCode = row.StandardReleaseRootCode,
            TypeLine = faces[0].TypeLine,
            ManaCost = faces[0].ManaCost,
            ManaSymbols = faces[0].ManaSymbols,
            ColorIdentitySymbols = SymbolProductRule.ColorIdentitySymbols(print.Payload.GetStrings("color_identity")),
            ThumbnailUri = faces[0].ThumbnailUri,
            Layout = row.Layout,
            Rarity = row.Rarity,
            Prices = prices,
            PricesDisplay = PriceDisplayProductRule.Display(prices, DisplayLocale),
            AvailableFinishes = FinishPriceProductRule.AvailableFinishes(
                row.IsNonfoilAvailable,
                row.IsFoilAvailable,
                row.IsEtchedAvailable,
                print.Payload),
            ImageUri = row.ImageUri,
            IconSvgUri = row.IconSvgUri,
            ScryfallUri = row.ScryfallUri,
            IsReleased = ReleaseStatusProductRule.IsReleased(releaseDate, Today),
            ReleaseStatus = ReleaseStatusProductRule.Status(releaseDate, Today),
            IsStandardFamilyPrint = row.IsStandardFamilyPrint,
            IsVariation = row.IsVariation,
            VariationOfPrintId = row.VariationOfPrintId,
            VariationRootPrintId = row.VariationRootPrintId,
            IsSpecialPrint = print.IsSpecial,
            TreatmentLabels = TreatmentLabelProductRule.Labels(print.Payload),
            PrintedText = print.Payload.GetString("printed_text"),
            FlavorText = print.Payload.GetString("flavor_text"),
            FaceCount = faces.Count,
            CardFaces = faces
        };
    }

    /// <summary>Individual print detail: the print representation plus purchase links and payload.</summary>
    public CatalogIndividualPrint PrintDetail(LoadedPrint print)
    {
        var summary = Print(print);

        return new CatalogIndividualPrint
        {
            Id = summary.Id,
            OracleCardId = summary.OracleCardId,
            Name = summary.Name,
            FaceNames = summary.FaceNames,
            SetCode = summary.SetCode,
            SetName = summary.SetName,
            CollectorNumber = summary.CollectorNumber,
            ReleasedAt = summary.ReleasedAt,
            ReleasedAtDisplay = summary.ReleasedAtDisplay,
            SetType = summary.SetType,
            ParentSetCode = summary.ParentSetCode,
            StandardReleaseRootCode = summary.StandardReleaseRootCode,
            TypeLine = summary.TypeLine,
            ManaCost = summary.ManaCost,
            ManaSymbols = summary.ManaSymbols,
            ColorIdentitySymbols = summary.ColorIdentitySymbols,
            ThumbnailUri = summary.ThumbnailUri,
            Layout = summary.Layout,
            Rarity = summary.Rarity,
            Prices = summary.Prices,
            PricesDisplay = summary.PricesDisplay,
            AvailableFinishes = summary.AvailableFinishes,
            ImageUri = summary.ImageUri,
            IconSvgUri = summary.IconSvgUri,
            ScryfallUri = summary.ScryfallUri,
            IsReleased = summary.IsReleased,
            ReleaseStatus = summary.ReleaseStatus,
            IsStandardFamilyPrint = summary.IsStandardFamilyPrint,
            IsVariation = summary.IsVariation,
            VariationOfPrintId = summary.VariationOfPrintId,
            VariationRootPrintId = summary.VariationRootPrintId,
            IsSpecialPrint = summary.IsSpecialPrint,
            TreatmentLabels = summary.TreatmentLabels,
            PrintedText = summary.PrintedText,
            FlavorText = summary.FlavorText,
            FaceCount = summary.FaceCount,
            CardFaces = summary.CardFaces,
            PurchaseLinks = PurchaseLinks(print.Payload),
            Payload = print.Payload.Root
        };
    }

    /// <summary>
    /// The provider's purchase links as stored, or an empty object when none are stored
    /// (a stored JSON <c>null</c> included). Non-string link values, which the string map
    /// cannot carry, are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string> PurchaseLinks(ProviderPayload payload)
    {
        var links = new Dictionary<string, string>(StringComparer.Ordinal);
        if (payload.Get("purchase_uris") is { ValueKind: JsonValueKind.Object } stored)
        {
            foreach (var link in stored.EnumerateObject())
            {
                if (link.Value.ValueKind == JsonValueKind.String)
                {
                    links[link.Name] = link.Value.GetString()!;
                }
            }
        }

        return links;
    }

    private static CatalogPrices Prices(LoadedPrint print)
    {
        var row = print.Row;
        return FinishPriceProductRule.MarketPrices(
            new StoredPrices(row.PriceUsd, row.PriceUsdFoil, row.PriceUsdEtched, row.PriceEur, row.PriceEurFoil, row.PriceTix),
            print.Payload);
    }

    private static ConceptText Concept(LoadedOracleCard card)
    {
        var faces = CardFaceProductRule.Faces(card.Payload);
        return new ConceptText(faces, faces[0], card.Payload.GetStrings("color_identity"));
    }

    private sealed record ConceptText(
        IReadOnlyList<CatalogCardFace> Faces,
        CatalogCardFace Front,
        IReadOnlyList<string> ColorIdentity);
}
