using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Pricing;

/// <summary>
/// One source element's pricing inputs: the six prices, the three finish flags, and the payload
/// patch (the merged payload keys
/// the element carries, with their source values).
/// </summary>
internal sealed record CatalogPricingInputs(
    decimal? PriceUsd,
    decimal? PriceUsdFoil,
    decimal? PriceUsdEtched,
    decimal? PriceEur,
    decimal? PriceEurFoil,
    decimal? PriceTix,
    bool IsNonfoilAvailable,
    bool IsFoilAvailable,
    bool IsEtchedAvailable,
    string PayloadPatch);

/// <summary>
/// Reads a pricing source element: only an object with a string <c>id</c> is priced; the
/// prices and finishes are read exactly as the import reads them; and only the
/// <see cref="MergedPayloadKeys"/> the element carries are merged into the stored payload.
/// </summary>
/// <remarks>
/// The price and finish rules are <see cref="CatalogPrintNormalizer"/>'s own, so the pricing
/// refresh and the import never read a price differently; a test pins that.
/// </remarks>
internal static class CatalogPricingPayload
{
    /// <summary>The payload keys a pricing refresh merges.</summary>
    public static IReadOnlyList<string> MergedPayloadKeys { get; } = ["prices", "finishes", "nonfoil", "foil", "etched"];

    /// <summary>
    /// The print id of an element to price: an object whose <c>id</c> is a string.
    /// Any other element is ignored. A string that is not a UUID is a format error.
    /// </summary>
    public static Guid? SourceId(JsonElement element, int elementIndex)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            new ProviderPayload(element).Get("id") is not { ValueKind: JsonValueKind.String } id)
        {
            return null;
        }

        return Guid.TryParseExact(id.GetString(), "D", out var parsed)
            ? parsed
            : throw new CatalogSourceFormatException($"Card source element {elementIndex} field id is not a UUID.");
    }

    /// <summary>The pricing inputs of a matched element.</summary>
    public static CatalogPricingInputs Read(JsonElement element, int elementIndex)
    {
        var payload = new ProviderPayload(element);
        return new CatalogPricingInputs(
            CatalogPrintNormalizer.Price(payload, "usd", elementIndex),
            CatalogPrintNormalizer.Price(payload, "usd_foil", elementIndex),
            CatalogPrintNormalizer.Price(payload, "usd_etched", elementIndex),
            CatalogPrintNormalizer.Price(payload, "eur", elementIndex),
            CatalogPrintNormalizer.Price(payload, "eur_foil", elementIndex),
            CatalogPrintNormalizer.Price(payload, "tix", elementIndex),
            CatalogPrintNormalizer.FinishAvailable(payload, "nonfoil"),
            CatalogPrintNormalizer.FinishAvailable(payload, "foil"),
            CatalogPrintNormalizer.FinishAvailable(payload, "etched"),
            Patch(payload));
    }

    /// <summary>
    /// The merged keys the element carries, with their source values (a JSON <c>null</c>
    /// included), as one JSON object. Merging it into the stored payload with <c>||</c>
    /// replaces each present key.
    /// </summary>
    private static string Patch(ProviderPayload payload)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var key in MergedPayloadKeys)
            {
                if (payload.Get(key) is { } value)
                {
                    writer.WritePropertyName(key);
                    value.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }
}
