using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Contracts;
using Grimoire.Server.Features.Collection.Internal.Persistence;
using Grimoire.Server.Features.Collection.Internal.Rules;

namespace Grimoire.Server.Features.Collection.Internal.Reading;

/// <summary>One grouped row with its print's valuation inputs and its valuation.</summary>
internal sealed record CollectionValuedGroup(
    CollectionGroupRow Row,
    CatalogPrintValuationInputs? Print,
    CollectionValuation Valuation)
{
    public Guid RepresentativeId => Guid.Parse(Row.RepresentativeId);

    public int CopyCount => checked((int)Row.CopyCount);

    public CollectionOrderKey OrderKey => new(
        Valuation.EstimatedValueUsd,
        Row.Name,
        Row.SetCode,
        Row.CollectorNumber,
        Row.Finish,
        Row.Condition,
        Row.Notes);
}

/// <summary>
/// Attaches catalog prints and valuation to grouped rows and builds the representations both
/// transports and the published contracts return. Prints are read only through
/// <see cref="ICatalogPrintLookup"/>; Collection never joins catalog tables.
/// </summary>
internal sealed class CollectionSummaries(ICatalogPrintLookup prints, ICatalogDisplayFormatting display)
{
    public async Task<IReadOnlyList<CollectionValuedGroup>> ValueAsync(
        IReadOnlyList<CollectionGroupRow> rows,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            return [];
        }

        var printIds = rows
            .Where(static row => row.CatalogPrintId is not null)
            .Select(static row => row.CatalogPrintId!.Value)
            .Distinct()
            .ToArray();
        var inputs = await prints.GetValuationInputsAsync(printIds, cancellationToken);
        return
        [
            .. rows.Select(row =>
            {
                var print = row.CatalogPrintId is { } id && inputs.TryGetValue(id, out var found) ? found : null;
                var copies = checked((int)row.CopyCount);
                return new CollectionValuedGroup(
                    row,
                    print,
                    CollectionValuationProductRule.Value(copies, row.Finish, row.Condition, print));
            })
        ];
    }

    /// <summary>The wire summary of a group under <paramref name="id"/>, in <paramref name="displayLocale"/>.</summary>
    public CollectionCardSummary Summary(CollectionValuedGroup group, Guid id, string displayLocale)
    {
        ArgumentNullException.ThrowIfNull(group);

        var row = group.Row;
        var valuation = group.Valuation;
        return new CollectionCardSummary(
            id,
            row.CatalogPrintId,
            ParseGame(row.Game),
            row.Name,
            row.SetCode,
            row.CollectorNumber,
            group.CopyCount,
            group.CopyCount,
            ParseFinish(row.Finish),
            ParseCondition(row.Condition),
            row.Notes,
            valuation.UnitPriceUsd,
            display.FormatCurrency(valuation.UnitPriceUsd, DisplayCurrencies.Usd, displayLocale),
            valuation.EstimatedValueUsd,
            display.FormatCurrency(valuation.EstimatedValueUsd, DisplayCurrencies.Usd, displayLocale),
            ParseStatus(valuation.Status));
    }

    /// <summary>The browser item's print: its Oracle card, set name, selectable finishes, and default finish.</summary>
    public static CollectionPrintRepresentation? Print(CollectionValuedGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (group.Print is not { } print)
        {
            return null;
        }

        var finishes = CollectionFinishProductRule.SelectableFinishes(print.IsNonfoilAvailable, print.IsFoilAvailable, print.IsEtchedAvailable);
        return new CollectionPrintRepresentation(
            print.OracleCardId,
            print.SetName,
            [.. finishes.Select(ParseFinish)],
            ParseFinish(finishes[0]));
    }

    /// <summary>The published group record, which carries no display string.</summary>
    public static CollectionGroup Group(CollectionValuedGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);

        var row = group.Row;
        return new CollectionGroup(
            group.RepresentativeId,
            row.CatalogPrintId,
            row.Game,
            row.Name,
            row.SetCode,
            row.CollectorNumber,
            row.Finish,
            row.Condition,
            row.Notes,
            group.CopyCount,
            group.Valuation.UnitPriceUsd,
            group.Valuation.EstimatedValueUsd,
            group.Valuation.Status);
    }

    public static CollectionAggregates Aggregate(IEnumerable<CollectionValuedGroup> groups) =>
        CollectionAggregatesProductRule.Aggregate(groups.Select(static group => (group.CopyCount, group.Valuation)));

    /// <summary>The different cards of the groups; a group's Oracle card is known only through its catalog print.</summary>
    public static int DifferentCards(IEnumerable<CollectionValuedGroup> groups) =>
        CollectionDifferentCardsProductRule.Count(groups.Select(static group => (group.Print?.OracleCardId, group.Row.Game, group.Row.Name)));

    public CollectionStatsRepresentation Stats(CollectionAggregates aggregates, int differentCards, string displayLocale)
    {
        ArgumentNullException.ThrowIfNull(aggregates);

        return new CollectionStatsRepresentation(
            aggregates.TotalValueUsd,
            display.FormatCurrency(aggregates.TotalValueUsd, DisplayCurrencies.Usd, displayLocale),
            aggregates.TotalCopies,
            aggregates.UniqueCards,
            differentCards,
            aggregates.PricedGroups,
            aggregates.MissingFinishGroups,
            aggregates.MissingPriceGroups);
    }

    public CollectionPricingRepresentation Pricing(CatalogPricingFreshnessSnapshot freshness, string displayLocale)
    {
        ArgumentNullException.ThrowIfNull(freshness);

        var status = freshness.Status switch
        {
            CatalogPricingFreshnessStatuses.Fresh => CollectionPricingStatus.Fresh,
            CatalogPricingFreshnessStatuses.Stale => CollectionPricingStatus.Stale,
            _ => CollectionPricingStatus.Missing
        };
        return new CollectionPricingRepresentation(
            status,
            freshness.RefreshedAt,
            display.FormatDateTime(freshness.RefreshedAt, displayLocale));
    }

    public static CollectionGame ParseGame(string game) => game switch
    {
        "mtg" => CollectionGame.Mtg,
        "pokemon" => CollectionGame.Pokemon,
        "lorcana" => CollectionGame.Lorcana,
        "yugioh" => CollectionGame.Yugioh,
        "other" => CollectionGame.Other,
        _ => throw new InvalidOperationException("A collection copy holds an unknown game.")
    };

    public static CollectionFinish ParseFinish(string finish) => finish switch
    {
        CollectionTokens.UnknownFinish => CollectionFinish.Unknown,
        CollectionTokens.Nonfoil => CollectionFinish.Nonfoil,
        CollectionTokens.Foil => CollectionFinish.Foil,
        CollectionTokens.Etched => CollectionFinish.Etched,
        _ => throw new InvalidOperationException("A collection copy holds an unknown finish.")
    };

    public static CollectionCondition ParseCondition(string condition) => condition switch
    {
        "mint" => CollectionCondition.Mint,
        "near_mint" => CollectionCondition.NearMint,
        "light_played" => CollectionCondition.LightPlayed,
        "moderately_played" => CollectionCondition.ModeratelyPlayed,
        "heavily_played" => CollectionCondition.HeavilyPlayed,
        "damaged" => CollectionCondition.Damaged,
        _ => throw new InvalidOperationException("A collection copy holds an unknown condition.")
    };

    private static CollectionValuationStatus ParseStatus(string status) => status switch
    {
        CollectionValuationStatuses.Priced => CollectionValuationStatus.Priced,
        CollectionValuationStatuses.MissingFinish => CollectionValuationStatus.MissingFinish,
        _ => CollectionValuationStatus.MissingPrice
    };
}
