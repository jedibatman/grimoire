namespace Grimoire.Server.Features.Decks.Internal.Reporting;

/// <summary>
/// The workspace "Ownership and value" report, Phoenix's <c>%Grimoire.Decks.Report{}</c>
/// without its <c>deck</c> member, which the workspace already carries
/// (migrate-decks-and-import design Decisions 10 and 11).
/// <para>
/// <b>Ownership fields.</b> When ownership is unknown (<see cref="DeckReportInput.OwnedCopies"/>
/// is null, design Decision 10), exactly these members are null and every other member is
/// still computed: <see cref="TotalOwnedQuantity"/>, <see cref="TotalMissingQuantity"/>,
/// <see cref="CurrentValueUsd"/>, <see cref="MissingValueUsd"/>,
/// <see cref="OwnedQuantityWithoutPrice"/>, <see cref="MissingQuantityWithoutPrice"/>, and,
/// on each entry, <see cref="DeckEntryReport.OwnedQuantity"/>,
/// <see cref="DeckEntryReport.MissingQuantity"/>, <see cref="DeckEntryReport.OwnedValueUsd"/>,
/// and <see cref="DeckEntryReport.MissingValueUsd"/>. When ownership is known, none of the
/// report totals is null; an entry's two values are null only when it has no price anchor.
/// </para>
/// <para>
/// <see cref="TotalRequiredQuantity"/>, <see cref="PriceAnchorUnavailableEntryCount"/>, each
/// entry's <see cref="DeckEntryReport.UnitPriceUsd"/>, and the curve, color, and legality
/// members are not ownership fields.
/// </para>
/// </summary>
internal sealed record DeckReport(
    IReadOnlyList<DeckEntryReport> Entries,
    long TotalRequiredQuantity,
    long? TotalOwnedQuantity,
    long? TotalMissingQuantity,
    decimal? CurrentValueUsd,
    decimal? MissingValueUsd,
    long? OwnedQuantityWithoutPrice,
    long? MissingQuantityWithoutPrice,
    int PriceAnchorUnavailableEntryCount,
    IReadOnlyList<DeckCurveBucket> CurveBuckets,
    long CurveUnavailableQuantity,
    IReadOnlyList<DeckColorTotal> ColorTotals,
    long ColorUnavailableQuantity,
    DeckLegalitySummary Legality);

/// <summary>
/// One entry's report, Phoenix's <c>%Report.EntryReport{}</c>. <see cref="Entry"/> is the
/// input entry; <see cref="DisplayPrintId"/> names the display print (the entry's exact print
/// when it has one, otherwise the Oracle card's featured print, otherwise none), whose
/// presentation the workspace takes from <c>ICatalogDeckCards</c>. Values keep the scale
/// Elixir <c>Decimal.mult/2</c> produces (<c>2.50 * 4</c> is <c>10.00</c>); a priced entry
/// with nothing owned or missing reports <c>0</c>. See <see cref="DeckReport"/> for the
/// ownership fields.
/// </summary>
internal sealed record DeckEntryReport(
    DeckReportEntry Entry,
    Guid? DisplayPrintId,
    int RequiredQuantity,
    int? OwnedQuantity,
    int? MissingQuantity,
    decimal? UnitPriceUsd,
    decimal? OwnedValueUsd,
    decimal? MissingValueUsd,
    long? ManaValue,
    string? CurveBucket,
    IReadOnlyList<string> ColorIdentity,
    string FormatLegalityStatus,
    string FormatLegalityLabel);

/// <summary>One mana-curve row: <c>0</c> through <c>5</c>, then <c>6+</c>.</summary>
internal sealed record DeckCurveBucket(string Label, long Quantity);

/// <summary>One color row: <c>W</c>, <c>U</c>, <c>B</c>, <c>R</c>, <c>G</c>, then <c>C</c>.</summary>
internal sealed record DeckColorTotal(string Symbol, string Label, long Quantity);

/// <summary>One legality row, in the order of <see cref="DeckLegalityStatuses.Order"/>.</summary>
internal sealed record DeckLegalityRow(string Status, string Label, long Quantity);

/// <summary>
/// The deck format's legality summary: the format token, its label (Phoenix's
/// <c>format_label/1</c>, such as <c>Commander</c>), and the five status rows.
/// </summary>
internal sealed record DeckLegalitySummary(string Format, string Label, IReadOnlyList<DeckLegalityRow> Statuses);

/// <summary>The legality status tokens of Phoenix's <c>@legality_status_order</c>, and their labels.</summary>
internal static class DeckLegalityStatuses
{
    public const string Legal = "legal";
    public const string NotLegal = "not_legal";
    public const string Restricted = "restricted";
    public const string Banned = "banned";
    public const string Unavailable = "unavailable";

    public static readonly IReadOnlyList<string> Order = [Legal, NotLegal, Restricted, Banned, Unavailable];

    /// <summary>Phoenix's <c>legality_label/1</c>; anything else is <c>Unavailable</c>.</summary>
    public static string Label(string status) => status switch
    {
        Legal => "Legal",
        NotLegal => "Not legal",
        Restricted => "Restricted",
        Banned => "Banned",
        _ => "Unavailable"
    };
}
