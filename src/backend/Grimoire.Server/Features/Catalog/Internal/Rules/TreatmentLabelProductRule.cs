using System.Text.Json;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// Humanizing and treatment labels, ported from Phoenix
/// <c>CardPresentation.treatment_labels/1</c> and <c>humanize/1</c>.
/// </summary>
internal sealed class TreatmentLabelProductRule : IProductRule
{
    // PCRE \s without Unicode mode: space, tab, line feed, vertical tab, form feed, return.
    private static readonly char[] AsciiWhitespace = [' ', '\t', '\n', '\u000B', '\f', '\r'];

    /// <summary>
    /// Splits on underscores and ASCII whitespace, capitalizes each word with
    /// <see cref="CatalogText.Capitalize"/>, and joins the words with spaces.
    /// </summary>
    public static string Humanize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        return string.Join(
            ' ',
            value
                .Replace('_', ' ')
                .Split(AsciiWhitespace, StringSplitOptions.RemoveEmptyEntries)
                .Select(CatalogText.Capitalize));
    }

    /// <summary>
    /// In order and without duplicates: the first promotion type, the first frame effect,
    /// the provider finish list (one value, or every distinct value joined by " / "), and
    /// the layout unless it is <c>normal</c> or <c>transform</c>, each humanized.
    /// </summary>
    public static IReadOnlyList<string> Labels(ProviderPayload payload)
    {
        var labels = new List<string>(4);
        AddFirst(labels, payload.GetArray("promo_types"));
        AddFirst(labels, payload.GetArray("frame_effects"));

        var finishes = payload.GetArray("finishes");
        if (finishes.Count > 0 && finishes.All(static finish => finish.ValueKind == JsonValueKind.String))
        {
            var distinct = finishes.Select(static finish => finish.GetString()!).Distinct(StringComparer.Ordinal);
            Add(labels, string.Join(" / ", distinct.Select(Humanize)));
        }

        if (payload.GetString("layout") is { } layout && layout is not ("normal" or "transform"))
        {
            Add(labels, Humanize(layout));
        }

        return labels;
    }

    private static void AddFirst(List<string> labels, IReadOnlyList<JsonElement> values)
    {
        if (values.Count > 0 && values[0].ValueKind == JsonValueKind.String)
        {
            Add(labels, Humanize(values[0].GetString()!));
        }
    }

    private static void Add(List<string> labels, string label)
    {
        if (!labels.Contains(label, StringComparer.Ordinal))
        {
            labels.Add(label);
        }
    }
}
