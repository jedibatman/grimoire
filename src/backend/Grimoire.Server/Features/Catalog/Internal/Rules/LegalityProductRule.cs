using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>Legality rows, ported from Phoenix <c>CardPresentation.legality_rows/1</c>.</summary>
internal sealed class LegalityProductRule : IProductRule
{
    private const string NotLegal = "not_legal";

    /// <summary>The thirteen formats, in display order.</summary>
    public static IReadOnlyList<(string Key, string Label)> Formats { get; } =
    [
        ("standard", "Standard"),
        ("alchemy", "Alchemy"),
        ("pioneer", "Pioneer"),
        ("historic", "Historic"),
        ("modern", "Modern"),
        ("brawl", "Brawl"),
        ("legacy", "Legacy"),
        ("timeless", "Timeless"),
        ("vintage", "Vintage"),
        ("pauper", "Pauper"),
        ("commander", "Commander"),
        ("penny", "Penny"),
        ("oathbreaker", "Oathbreaker")
    ];

    /// <summary>
    /// Exactly the thirteen formats. A format the provider omits is <c>not_legal</c>. A
    /// non-string provider value, which the frozen string <c>status</c> cannot carry, is
    /// treated as omitted; Phoenix passed it through and displayed it as "Not legal".
    /// </summary>
    public static IReadOnlyList<CatalogLegalityRow> Rows(ProviderPayload payload)
    {
        var legalities = payload.GetObject("legalities");
        return [.. Formats.Select(format =>
        {
            var status = legalities.GetString(format.Key) ?? NotLegal;
            return new CatalogLegalityRow(format.Key, format.Label, status, DisplayStatus(status));
        })];
    }

    /// <summary>Legal, Not legal, Restricted, Banned, or the humanized provider value.</summary>
    public static string DisplayStatus(string status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return status switch
        {
            "legal" => "Legal",
            NotLegal => "Not legal",
            "restricted" => "Restricted",
            "banned" => "Banned",
            _ => TreatmentLabelProductRule.Humanize(status)
        };
    }
}
