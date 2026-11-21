using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Ingestion;
using Grimoire.Server.Features.Catalog.Internal.Rules;

namespace Grimoire.Server.Features.Catalog.Internal.Pricing;

/// <summary>
/// One source element's pricing inputs, as Phoenix <c>pricing_refresh_row/3</c> builds them:
/// the six prices, the three finish flags, and the payload patch (the merged payload keys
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
/// Reads a pricing source element as Phoenix's pricing refresh does: <c>apply_pricing_payload/4</c>
/// matches only an object with a string <c>id</c>; <c>price_value/2</c> and
/// <c>finish_available?/2</c> read the prices and finishes exactly as the import does; and
/// <c>pricing_refresh_payload/2</c> merges only the <see cref="MergedPayloadKeys"/> the
/// element carries into the stored payload.
/// </summary>
/// <remarks>
/// The price and finish rules are <see cref="CatalogPrintNormalizer"/>'s own, so the pricing
/// refresh and the import never read a price differently; a parity test pins that.
/// </remarks>
internal static class CatalogPricingPayload
{
    /// <summary>The payload keys a pricing refresh merges (Phoenix <c>pricing_refresh_payload/2</c>).</summary>
    public static IReadOnlyList<string> MergedPayloadKeys { get; } = ["prices", "finishes", "nonfoil", "foil", "etched"];

    /// <summary>
    /// The print id of an element Phoenix would price: an object whose <c>id</c> is a string.
    /// Any other element is ignored. A string that is not a UUID is a format error, as
    /// Phoenix's <c>id in ^ids</c> cast raised.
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
    /// included), as one JSON object. Merging it into the stored payload with <c>||</c> is
    /// Phoenix's <c>Map.put</c> for each present key.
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
