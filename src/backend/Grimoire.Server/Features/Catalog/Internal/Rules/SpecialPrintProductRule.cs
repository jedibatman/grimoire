using System.Text.Json;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Rules;

/// <summary>
/// The special-print rule, ported from Phoenix <c>special_print_payload?/2</c>. It decides
/// print grouping and display order and, on the target, every reported
/// <c>is_special_print</c> flag (target fix 3; Phoenix's serializer used a partial rule
/// that missed blank tokens).
/// </summary>
internal sealed class SpecialPrintProductRule : IProductRule
{
    private static readonly string[] SpecialSetTypes = ["memorabilia", "art_series"];
    private static readonly string[] BlankSpecialLayouts = ["art_series", "token"];

    /// <summary>
    /// A print is special when its set type is <c>art_series</c> or <c>memorabilia</c>, its
    /// layout is <c>art_series</c>, its set name contains "art series" in any case, or its
    /// type line, Oracle text, and mana cost are all blank and its layout is
    /// <c>art_series</c> or <c>token</c>.
    /// </summary>
    /// <remarks>
    /// The sources follow Phoenix: the layout prefers the payload over the column, while
    /// the set type and set name prefer the column over the payload. The blank check reads
    /// the payload's top-level fields only.
    /// </remarks>
    public static bool IsSpecial(
        ProviderPayload payload,
        string? columnLayout,
        string? columnSetType,
        string? columnSetName)
    {
        var layout = payload.GetTruthy("layout") is { } payloadLayout
            ? payloadLayout.ValueKind == JsonValueKind.String ? payloadLayout.GetString() : null
            : columnLayout;
        var setType = columnSetType ?? payload.GetString("set_type");
        var setName = columnSetName ?? payload.GetString("set_name") ?? string.Empty;

        return (setType is not null && SpecialSetTypes.Contains(setType, StringComparer.Ordinal)) ||
               layout == "art_series" ||
               CatalogText.Downcase(setName).Contains("art series", StringComparison.Ordinal) ||
               (GameplayMetadataMissing(payload) &&
                layout is not null &&
                BlankSpecialLayouts.Contains(layout, StringComparer.Ordinal));
    }

    private static bool GameplayMetadataMissing(ProviderPayload payload)
    {
        return IsBlank(payload.Get("type_line")) &&
               IsBlank(payload.Get("oracle_text")) &&
               IsBlank(payload.Get("mana_cost"));
    }

    /// <summary><c>blank_string?/1</c>: absent or null is blank; a string is blank when it trims empty; anything else is not.</summary>
    private static bool IsBlank(JsonElement? value)
    {
        return value switch
        {
            null => true,
            { ValueKind: JsonValueKind.Null } => true,
            { ValueKind: JsonValueKind.String } text => CatalogText.IsBlank(text.GetString()!),
            _ => false
        };
    }
}
