using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Reading;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>The preferred-size orders for provider images.</summary>
internal enum CatalogImageSize
{
    /// <summary>small, normal, large.</summary>
    Thumbnail,

    /// <summary>normal, large, small.</summary>
    Standard,

    /// <summary>large, normal, small.</summary>
    Enlarged
}

/// <summary>
/// Card faces and images, ported from Phoenix <c>CardPresentation.card_faces/1</c>,
/// <c>build_face/2</c>, and <c>image_uri_from_sources/2</c>.
/// </summary>
/// <remarks>
/// A face field that is absent, <c>null</c>, or <c>false</c> falls back to the card-level
/// value. The frozen records hold strings, so a non-string provider value reads as
/// <c>null</c>; Phoenix would have passed it through.
/// </remarks>
internal sealed class CardFaceProductRule : IProductRule
{
    /// <summary>
    /// The provider's card faces, or the card itself as the single face when it has no
    /// non-empty face list.
    /// </summary>
    public static IReadOnlyList<CatalogCardFace> Faces(ProviderPayload payload)
    {
        var faces = payload.GetArray("card_faces");
        if (faces.Count == 0)
        {
            return [BuildFace(ProviderPayload.Empty, payload, 0)];
        }

        return [.. faces.Select((face, index) => BuildFace(
            face.ValueKind == JsonValueKind.Object ? new ProviderPayload(face) : ProviderPayload.Empty,
            payload,
            index))];
    }

    /// <summary>
    /// The first image URI among the sources in order, each source trying the preferred
    /// sizes of <paramref name="size"/> in order; <c>null</c> when none is available.
    /// </summary>
    public static string? ImageUri(CatalogImageSize size, params ReadOnlySpan<ProviderPayload> sources)
    {
        string[] keys = size switch
        {
            CatalogImageSize.Thumbnail => ["small", "normal", "large"],
            CatalogImageSize.Standard => ["normal", "large", "small"],
            CatalogImageSize.Enlarged => ["large", "normal", "small"],
            _ => throw new ArgumentOutOfRangeException(nameof(size), size, null)
        };

        foreach (var source in sources)
        {
            if (source.Get("image_uris") is not { ValueKind: JsonValueKind.Object } uris)
            {
                continue;
            }

            var images = new ProviderPayload(uris);
            foreach (var key in keys)
            {
                if (images.GetString(key) is { } uri)
                {
                    return uri;
                }
            }
        }

        return null;
    }

    /// <summary><c>face_field/3</c>: the face value unless it is absent, <c>null</c>, or <c>false</c>, then the card value.</summary>
    public static string? FaceField(ProviderPayload face, ProviderPayload card, string field)
    {
        var value = face.GetTruthy(field) ?? card.Get(field);
        return value is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
    }

    private static CatalogCardFace BuildFace(ProviderPayload face, ProviderPayload card, int index)
    {
        var manaCost = FaceField(face, card, "mana_cost");
        var oracleText = FaceField(face, card, "oracle_text");
        var lines = OracleTextProductRule.Lines(oracleText);

        return new CatalogCardFace
        {
            Index = index,
            Name = FaceField(face, card, "name") ?? string.Empty,
            ManaCost = manaCost,
            ManaSymbols = SymbolProductRule.ManaSymbols(manaCost),
            TypeLine = FaceField(face, card, "type_line"),
            OracleText = oracleText,
            OracleTextLines = lines,
            OracleTextSegments = OracleTextProductRule.Segments(lines),
            ImageUri = ImageUri(CatalogImageSize.Standard, face, card),
            ModalImageUri = ImageUri(CatalogImageSize.Enlarged, face, card),
            ThumbnailUri = ImageUri(CatalogImageSize.Thumbnail, face, card)
        };
    }
}
