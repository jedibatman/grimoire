using System.Text.Json;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Contracts;

namespace Grimoire.Server.Features.Analytics.Internal.Rules;

/// <summary>The stored product-event vocabulary.</summary>
internal static class AnalyticsProductEventVocabulary
{
    public const string CollectionAddContextSelected = "collection_add_context_selected";
    public const string PackSetSelected = "pack_set_selected";
    public const string CollectionCardCreated = "collection_card_created";
    public const string CollectionAddUndone = "collection_add_undone";
    public const string RepeatMaintenanceSaved = "repeat_maintenance_saved";
    public const string ValueSurfaceEngaged = "value_surface_engaged";

    public const string CollectionIndex = "collection_index";
    public const string CatalogIndex = "catalog_index";
    public const string CatalogShow = "catalog_show";
    public const string CardForm = "card_form";
    public const string CardShow = "card_show";
    public const string QuickAdd = "quick_add";

    public const string Mobile = "mobile";
    public const string Tablet = "tablet";
    public const string Desktop = "desktop";
    public const string UnknownDevice = "unknown";

    public const string SingleCard = "single_card";
    public const string Pack = "pack";
    public const string Manual = "manual";

    public const string CollectionOverview = "collection_overview";
    public const string HighestValueSort = "highest_value_sort";
    public const string CardDetail = "card_detail";

    public const string Save = "save";
    public const string SaveAndAddAnother = "save_and_add_another";
    public const string AddOne = "add_one";
    public const string ValueDescending = "value_desc";

    /// <summary>Each event name and the surfaces it allows.</summary>
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> AllowedSurfaces { get; } =
        new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
        {
            [CollectionAddContextSelected] = Set(CollectionIndex, CatalogIndex),
            [PackSetSelected] = Set(CatalogIndex),
            [CollectionCardCreated] = Set(CardForm, CatalogShow, QuickAdd),
            [CollectionAddUndone] = Set(QuickAdd, CatalogShow),
            [RepeatMaintenanceSaved] = Set(CardForm),
            [ValueSurfaceEngaged] = Set(CollectionIndex, CardShow)
        };

    private static HashSet<string> Set(params string[] values) => new(values, StringComparer.Ordinal);
}

/// <summary>A submitted product event, with the wire's camelCase members.</summary>
internal sealed record AnalyticsProductEventBody(
    string? EventName,
    string? Surface,
    string? DeviceClass,
    string? AcquisitionContext,
    string? ValueIntent,
    IReadOnlyDictionary<string, JsonElement>? Metadata);

/// <summary>
/// An accepted event as stored: the snake_case vocabulary values and the metadata under
/// snake_case keys, each value a <see cref="string"/>, a <see cref="long"/>, or
/// <see langword="null"/> (an explicit null <c>catalog_print_id</c>).
/// </summary>
internal sealed record AnalyticsNormalizedProductEvent(
    string EventName,
    string Surface,
    string DeviceClass,
    string? AcquisitionContext,
    string? ValueIntent,
    IReadOnlyDictionary<string, object?> Metadata);

/// <summary>A normalized event, or the wire paths of the fields that refused it.</summary>
internal abstract record AnalyticsProductEventResult
{
    private AnalyticsProductEventResult()
    {
    }

    public sealed record Accepted(AnalyticsNormalizedProductEvent Event) : AnalyticsProductEventResult;

    /// <summary>
    /// The failing wire members, in field order: <c>eventName</c>, <c>surface</c>,
    /// <c>acquisitionContext</c>, <c>valueIntent</c>, then each metadata member by its bare name
    /// (<c>setCode</c>).
    /// </summary>
    public sealed record Rejected(IReadOnlyList<string> FieldKeys) : AnalyticsProductEventResult;
}

/// <summary>
/// The product-event vocabulary and validation:
/// <list type="bullet">
/// <item>The event name must be known and the surface allowed for it; an unknown device
/// class normalizes to <c>unknown</c>; the acquisition context and value intent normalize to
/// their vocabulary or none.</item>
/// <item><c>collection_add_context_selected</c> requires a context; <c>pack_set_selected</c>
/// stores <c>pack</c> whatever was sent; <c>value_surface_engaged</c> requires a value
/// intent. Other events take an optional context and store no value intent.</item>
/// <item>Each event reads only its own metadata members, and a member applies only in its
/// own context: <c>from</c> on <c>catalog_index</c>, <c>sort</c> with
/// <c>highest_value_sort</c>, and <c>cardId</c> with <c>card_detail</c>. Every other
/// member is dropped. An applicable member with an invalid value refuses the event.</item>
/// <item><c>collection_add_undone</c> reads no metadata member, so it stores none.</item>
/// <item>A member the body omits is omitted from the stored metadata, except
/// <c>save_mode</c>, which defaults to <c>save</c>, and <c>catalog_print_id</c>, which is
/// stored as JSON null when the body omits <c>catalogPrintId</c> or sends <see langword="null"/>.</item>
/// </list>
/// The 4 KiB body limit belongs to the transport.
/// </summary>
internal sealed class AnalyticsProductEventProductRule : IProductRule
{
    public const string EventNameField = "eventName";
    public const string SurfaceField = "surface";
    public const string AcquisitionContextField = "acquisitionContext";
    public const string ValueIntentField = "valueIntent";

    public const string FromMember = "from";
    public const string SetCodeMember = "setCode";
    public const string CardIdMember = "cardId";
    public const string CatalogPrintIdMember = "catalogPrintId";
    public const string QuantityMember = "quantity";
    public const string SaveModeMember = "saveMode";
    public const string SortMember = "sort";

    public const int MaxSetCodeLength = 32;

    private static readonly IReadOnlyDictionary<string, JsonElement> NoMetadata =
        new Dictionary<string, JsonElement>(StringComparer.Ordinal);

    public static AnalyticsProductEventResult Normalize(AnalyticsProductEventBody body)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (body.EventName is not { } eventName
            || !AnalyticsProductEventVocabulary.AllowedSurfaces.TryGetValue(eventName, out var surfaces))
        {
            return new AnalyticsProductEventResult.Rejected([EventNameField]);
        }

        var errors = new List<string>();
        var surface = body.Surface is { } candidate && surfaces.Contains(candidate) ? candidate : null;
        if (surface is null)
        {
            errors.Add(SurfaceField);
        }

        var context = NormalizeAcquisitionContext(body.AcquisitionContext);
        string? valueIntent = null;
        var metadata = new MetadataReader(body.Metadata ?? NoMetadata);

        switch (eventName)
        {
            case AnalyticsProductEventVocabulary.CollectionAddContextSelected:
                if (context is null)
                {
                    errors.Add(AcquisitionContextField);
                }

                if (surface == AnalyticsProductEventVocabulary.CatalogIndex)
                {
                    metadata.TakeExact(FromMember, "from", AnalyticsProductEventVocabulary.CatalogIndex);
                }

                break;

            case AnalyticsProductEventVocabulary.PackSetSelected:
                context = AnalyticsProductEventVocabulary.Pack;
                metadata.TakeSetCode(SetCodeMember, "set_code");
                break;

            case AnalyticsProductEventVocabulary.CollectionCardCreated:
                metadata.TakeUuid(CardIdMember, "card_id", allowNull: false);
                metadata.TakeUuid(CatalogPrintIdMember, "catalog_print_id", allowNull: true);
                metadata.TakeQuantity(QuantityMember, "quantity");
                metadata.TakeSaveMode(SaveModeMember, "save_mode");
                break;

            case AnalyticsProductEventVocabulary.RepeatMaintenanceSaved:
                metadata.TakeUuid(CardIdMember, "card_id", allowNull: false);
                metadata.TakeUuid(CatalogPrintIdMember, "catalog_print_id", allowNull: true);
                metadata.TakeQuantity(QuantityMember, "quantity");
                break;

            case AnalyticsProductEventVocabulary.CollectionAddUndone:
                break;

            case AnalyticsProductEventVocabulary.ValueSurfaceEngaged:
                valueIntent = NormalizeValueIntent(body.ValueIntent);
                if (valueIntent is null)
                {
                    errors.Add(ValueIntentField);
                }
                else if (valueIntent == AnalyticsProductEventVocabulary.HighestValueSort)
                {
                    metadata.TakeExact(SortMember, "sort", AnalyticsProductEventVocabulary.ValueDescending);
                }
                else if (valueIntent == AnalyticsProductEventVocabulary.CardDetail)
                {
                    metadata.TakeUuid(CardIdMember, "card_id", allowNull: false);
                }

                break;
        }

        errors.AddRange(metadata.Errors);
        if (errors.Count > 0 || surface is null)
        {
            return new AnalyticsProductEventResult.Rejected(errors);
        }

        return new AnalyticsProductEventResult.Accepted(new AnalyticsNormalizedProductEvent(
            eventName,
            surface,
            NormalizeDeviceClass(body.DeviceClass),
            context,
            valueIntent,
            metadata.Stored));
    }

    /// <summary>A known device class, or <c>unknown</c> for any other value or none.</summary>
    public static string NormalizeDeviceClass(string? value) => value switch
    {
        AnalyticsProductEventVocabulary.Mobile => AnalyticsProductEventVocabulary.Mobile,
        AnalyticsProductEventVocabulary.Tablet => AnalyticsProductEventVocabulary.Tablet,
        AnalyticsProductEventVocabulary.Desktop => AnalyticsProductEventVocabulary.Desktop,
        _ => AnalyticsProductEventVocabulary.UnknownDevice
    };

    /// <summary>A known acquisition context, or none for any other value.</summary>
    public static string? NormalizeAcquisitionContext(string? value) => value switch
    {
        AnalyticsProductEventVocabulary.SingleCard => AnalyticsProductEventVocabulary.SingleCard,
        AnalyticsProductEventVocabulary.Pack => AnalyticsProductEventVocabulary.Pack,
        AnalyticsProductEventVocabulary.Manual => AnalyticsProductEventVocabulary.Manual,
        _ => null
    };

    /// <summary>A known value intent, or none for any other value.</summary>
    public static string? NormalizeValueIntent(string? value) => value switch
    {
        AnalyticsProductEventVocabulary.CollectionOverview => AnalyticsProductEventVocabulary.CollectionOverview,
        AnalyticsProductEventVocabulary.HighestValueSort => AnalyticsProductEventVocabulary.HighestValueSort,
        AnalyticsProductEventVocabulary.CardDetail => AnalyticsProductEventVocabulary.CardDetail,
        _ => null
    };

    /// <summary>Reads the applicable members, storing valid values and naming invalid ones.</summary>
    private sealed class MetadataReader(IReadOnlyDictionary<string, JsonElement> members)
    {
        public Dictionary<string, object?> Stored { get; } = new(StringComparer.Ordinal);

        public List<string> Errors { get; } = [];

        public void TakeExact(string member, string key, string expected)
        {
            if (TryGet(member, out var value))
            {
                Store(member, key, value.ValueKind == JsonValueKind.String && value.GetString() == expected ? expected : null);
            }
        }

        /// <summary>Trimmed, uppercased, and 1 to 32 Unicode scalar values long.</summary>
        public void TakeSetCode(string member, string key)
        {
            if (!TryGet(member, out var value))
            {
                return;
            }

            var setCode = value.ValueKind == JsonValueKind.String
                ? TextCaseMapping.Upcase(AnalyticsText.Trim(value.GetString()!))
                : null;
            var length = setCode?.EnumerateRunes().Count() ?? 0;
            Store(member, key, length is >= 1 and <= MaxSetCodeLength ? setCode : null);
        }

        /// <summary>
        /// A 36-character hyphenated UUID, stored in lowercase. With <paramref name="allowNull"/>,
        /// an absent or <see langword="null"/> member is stored as JSON null.
        /// </summary>
        public void TakeUuid(string member, string key, bool allowNull)
        {
            var present = TryGet(member, out var value);
            if (!present && !allowNull)
            {
                return;
            }

            if (allowNull && (!present || value.ValueKind == JsonValueKind.Null))
            {
                Stored[key] = null;
                return;
            }

            var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;
            Store(member, key, IsHyphenatedUuid(text) && Guid.TryParseExact(text, "D", out var id) ? id.ToString("D") : null);
        }

        /// <summary>
        /// Exactly 8-4-4-4-12 hex digits; <see cref="Guid.TryParseExact(string, string, out Guid)"/>
        /// alone would also take a <c>+</c> or <c>0x</c> inside a group.
        /// </summary>
        private static bool IsHyphenatedUuid(string text)
        {
            if (text.Length != 36)
            {
                return false;
            }

            for (var index = 0; index < text.Length; index++)
            {
                var valid = index is 8 or 13 or 18 or 23 ? text[index] == '-' : char.IsAsciiHexDigit(text[index]);
                if (!valid)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>A JSON integer from 1 to 2,147,483,647.</summary>
        public void TakeQuantity(string member, string key)
        {
            if (!TryGet(member, out var value))
            {
                return;
            }

            if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var quantity) && quantity is >= 1 and <= int.MaxValue)
            {
                Stored[key] = quantity;
            }
            else
            {
                Errors.Add(member);
            }
        }

        /// <summary><c>save</c>, <c>save_and_add_another</c>, or <c>add_one</c>; absent or null is <c>save</c>.</summary>
        public void TakeSaveMode(string member, string key)
        {
            if (!TryGet(member, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                Stored[key] = AnalyticsProductEventVocabulary.Save;
                return;
            }

            var mode = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            Store(
                member,
                key,
                mode is AnalyticsProductEventVocabulary.Save
                    or AnalyticsProductEventVocabulary.SaveAndAddAnother
                    or AnalyticsProductEventVocabulary.AddOne
                    ? mode
                    : null);
        }

        private bool TryGet(string member, out JsonElement value) =>
            members.TryGetValue(member, out value) && value.ValueKind != JsonValueKind.Undefined;

        private void Store(string member, string key, string? value)
        {
            if (value is null)
            {
                Errors.Add(member);
            }
            else
            {
                Stored[key] = value;
            }
        }
    }
}
