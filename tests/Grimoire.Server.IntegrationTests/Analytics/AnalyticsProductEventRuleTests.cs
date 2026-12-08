using System.Text.Json;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using static Grimoire.Server.IntegrationTests.Analytics.AnalyticsVectors;

namespace Grimoire.Server.IntegrationTests.Analytics;

/// <summary>
/// The product-event vocabulary and validation: every stored shape in the event vectors is
/// accepted exactly, and every refusal rule names its field.
/// </summary>
public sealed class AnalyticsProductEventRuleTests
{
    private const string CardId = "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d";
    private const string PrintId = "0b0c8a3e-6f2d-4c47-9a3e-1d2f3a4b5c6d";

    [Fact]
    public void AcceptedShapesMatchTheVectors()
    {
        foreach (var vector in Cases(Events, EventCases))
        {
            var body = vector.GetProperty("body");
            var stored = vector.GetProperty("stored");

            var result = AnalyticsProductEventProductRule.Normalize(new AnalyticsProductEventBody(
                Text(body, "eventName"),
                Text(body, "surface"),
                Text(body, "deviceClass"),
                Text(body, "acquisitionContext"),
                Text(body, "valueIntent"),
                body.TryGetProperty("metadata", out var metadata) ? Members(metadata) : null));

            var accepted = Assert.IsType<AnalyticsProductEventResult.Accepted>(result);
            var normalized = accepted.Event;
            Assert.Equal(
                (Text(stored, "eventName"), Text(stored, "surface"), Text(stored, "deviceClass"), Text(stored, "acquisitionContext"), Text(stored, "valueIntent")),
                (normalized.EventName, normalized.Surface, normalized.DeviceClass, normalized.AcquisitionContext, normalized.ValueIntent));
            Assert.Equal(StoredMetadata(stored.GetProperty("metadata")), Canonical(normalized.Metadata));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("collection_card_deleted")]
    [InlineData("Pack_Set_Selected")]
    [InlineData("")]
    public void RefusesAnUnknownEventName(string? eventName)
    {
        AssertRejected(Body(eventName, "catalog_index", metadata: """{"setCode":""}"""), "eventName");
    }

    [Theory]
    [InlineData("collection_add_context_selected", "card_form")]
    [InlineData("collection_add_context_selected", null)]
    [InlineData("pack_set_selected", "card_show")]
    [InlineData("pack_set_selected", "collection_index")]
    [InlineData("collection_card_created", "card_show")]
    [InlineData("collection_card_created", "Card_Form")]
    [InlineData("collection_card_created", "Quick_Add")]
    [InlineData("collection_add_undone", "card_form")]
    [InlineData("collection_add_undone", "collection_index")]
    [InlineData("collection_add_undone", null)]
    [InlineData("repeat_maintenance_saved", "catalog_show")]
    [InlineData("value_surface_engaged", "catalog_index")]
    [InlineData("value_surface_engaged", "dashboard")]
    public void RefusesASurfaceTheEventDoesNotAllow(string eventName, string? surface)
    {
        AssertRejected(
            Body(eventName, surface, acquisitionContext: "pack", valueIntent: "collection_overview"),
            "surface");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("bulk")]
    [InlineData("PACK")]
    public void RefusesAnAddContextSelectionWithoutAContext(string? acquisitionContext)
    {
        AssertRejected(Body("collection_add_context_selected", "collection_index", acquisitionContext: acquisitionContext), "acquisitionContext");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("portfolio")]
    public void RefusesAValueEngagementWithoutAValueIntent(string? valueIntent)
    {
        AssertRejected(Body("value_surface_engaged", "collection_index", valueIntent: valueIntent), "valueIntent");
    }

    [Theory]
    [InlineData("""{"from":"collection_index"}""")]
    [InlineData("""{"from":null}""")]
    [InlineData("""{"from":1}""")]
    public void RefusesAnInvalidFrom(string metadata)
    {
        AssertRejected(Body("collection_add_context_selected", "catalog_index", acquisitionContext: "pack", metadata: metadata), "from");
    }

    [Theory]
    [InlineData("""{"setCode":""}""")]
    [InlineData("""{"setCode":" \u3000 "}""")]
    [InlineData("""{"setCode":"ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456"}""")]
    [InlineData("""{"setCode":null}""")]
    [InlineData("""{"setCode":42}""")]
    public void RefusesAnInvalidSetCode(string metadata)
    {
        AssertRejected(Body("pack_set_selected", "catalog_index", metadata: metadata), "setCode");
    }

    [Theory]
    [InlineData("collection_card_created", "card_form", "cardId", "\"1a2b3c4d5e6f4a7b8c9d0e1f2a3b4c5d\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "\"{1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d}\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "\" 1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "\"card-1\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "\"+1a2b3c4-5e6f-4a7b-8c9d-0e1f2a3b4c5d\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "\"0x1a2b3c-5e6f-4a7b-8c9d-0e1f2a3b4c5d\"")]
    [InlineData("collection_card_created", "card_form", "cardId", "null")]
    [InlineData("collection_card_created", "card_form", "cardId", "7")]
    [InlineData("collection_card_created", "card_form", "catalogPrintId", "\"not-a-print\"")]
    [InlineData("collection_card_created", "card_form", "catalogPrintId", "false")]
    [InlineData("collection_card_created", "card_form", "quantity", "0")]
    [InlineData("collection_card_created", "card_form", "quantity", "-1")]
    [InlineData("collection_card_created", "card_form", "quantity", "2147483648")]
    [InlineData("collection_card_created", "card_form", "quantity", "4.5")]
    [InlineData("collection_card_created", "card_form", "quantity", "4.0")]
    [InlineData("collection_card_created", "card_form", "quantity", "4e0")]
    [InlineData("collection_card_created", "card_form", "quantity", "\"4\"")]
    [InlineData("collection_card_created", "card_form", "quantity", "null")]
    [InlineData("collection_card_created", "card_form", "quantity", "true")]
    [InlineData("collection_card_created", "card_form", "saveMode", "\"later\"")]
    [InlineData("collection_card_created", "card_form", "saveMode", "\"SAVE\"")]
    [InlineData("collection_card_created", "card_form", "saveMode", "1")]
    [InlineData("collection_card_created", "quick_add", "saveMode", "\"ADD_ONE\"")]
    [InlineData("collection_card_created", "quick_add", "saveMode", "\"add one\"")]
    [InlineData("repeat_maintenance_saved", "card_form", "cardId", "\"card-1\"")]
    [InlineData("repeat_maintenance_saved", "card_form", "catalogPrintId", "12")]
    [InlineData("repeat_maintenance_saved", "card_form", "quantity", "0")]
    public void RefusesAnInvalidCardSaveMember(string eventName, string surface, string member, string value)
    {
        AssertRejected(Body(eventName, surface, metadata: $$"""{"{{member}}":{{value}}}"""), member);
    }

    [Theory]
    [InlineData("highest_value_sort", "sort", "\"name\"")]
    [InlineData("highest_value_sort", "sort", "null")]
    [InlineData("card_detail", "cardId", "\"card-1\"")]
    [InlineData("card_detail", "cardId", "null")]
    public void RefusesAnInvalidValueEngagementMember(string valueIntent, string member, string value)
    {
        var surface = valueIntent == "card_detail" ? "card_show" : "collection_index";
        AssertRejected(Body("value_surface_engaged", surface, valueIntent: valueIntent, metadata: $$"""{"{{member}}":{{value}}}"""), member);
    }

    [Fact]
    public void NamesEveryFailingFieldInWireOrder()
    {
        AssertRejected(Body("pack_set_selected", "card_show", metadata: """{"setCode":""}"""), "surface", "setCode");
        AssertRejected(Body("collection_add_context_selected", "card_form", acquisitionContext: "bulk"), "surface", "acquisitionContext");
        AssertRejected(
            Body("collection_card_created", "card_form", metadata: """{"saveMode":"x","quantity":0,"catalogPrintId":1,"cardId":"x"}"""),
            "cardId", "catalogPrintId", "quantity", "saveMode");
    }

    [Theory]
    [InlineData(" mh3 ", "MH3")]
    [InlineData("\u3000mh3\u00A0", "MH3")]
    [InlineData("ltr", "LTR")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZ012345", "ABCDEFGHIJKLMNOPQRSTUVWXYZ012345")]
    public void StoresTheSetCodeTrimmedAndUppercased(string setCode, string stored)
    {
        var normalized = AssertAccepted(Body("pack_set_selected", "catalog_index", acquisitionContext: "single_card", metadata: JsonSerializer.Serialize(new { setCode })));

        Assert.Equal("pack", normalized.AcquisitionContext);
        Assert.Equal(new Dictionary<string, object?> { ["set_code"] = stored }, normalized.Metadata);
    }

    [Fact]
    public void DropsUnknownAndInapplicableMetadataMembers()
    {
        var ownerless = AssertAccepted(Body(
            "collection_card_created",
            "card_form",
            metadata: $$"""{"cardId":"{{CardId}}","quantity":4,"saveMode":"save_and_add_another","userId":"{{PrintId}}","setCode":"LEA","sort":"value_desc"}"""));
        Assert.Equal(
            new Dictionary<string, object?> { ["card_id"] = CardId, ["catalog_print_id"] = null, ["quantity"] = 4L, ["save_mode"] = "save_and_add_another" },
            ownerless.Metadata);

        var fromOnCollection = AssertAccepted(Body("collection_add_context_selected", "collection_index", acquisitionContext: "pack", metadata: """{"from":"elsewhere"}"""));
        Assert.Empty(fromOnCollection.Metadata);

        var sortWithCardDetail = AssertAccepted(Body("value_surface_engaged", "card_show", valueIntent: "card_detail", metadata: $$"""{"sort":"bogus","cardId":"{{CardId}}"}"""));
        Assert.Equal(new Dictionary<string, object?> { ["card_id"] = CardId }, sortWithCardDetail.Metadata);

        var cardIdWithSort = AssertAccepted(Body("value_surface_engaged", "collection_index", valueIntent: "highest_value_sort", metadata: """{"cardId":"bogus"}"""));
        Assert.Empty(cardIdWithSort.Metadata);

        var maintenance = AssertAccepted(Body("repeat_maintenance_saved", "card_form", metadata: """{"saveMode":"later","quantity":3}"""));
        Assert.Equal(new Dictionary<string, object?> { ["catalog_print_id"] = null, ["quantity"] = 3L }, maintenance.Metadata);

        var overview = AssertAccepted(Body("value_surface_engaged", "collection_index", valueIntent: "collection_overview", metadata: """{"sort":"bogus","cardId":"bogus"}"""));
        Assert.Empty(overview.Metadata);
    }

    [Fact]
    public void StoresNothingForAnOmittedFromOrSetCode()
    {
        Assert.Empty(AssertAccepted(Body("collection_add_context_selected", "catalog_index", acquisitionContext: "pack", metadata: "{}")).Metadata);
        Assert.Empty(AssertAccepted(Body("pack_set_selected", "catalog_index", metadata: "{}")).Metadata);
        Assert.Empty(AssertAccepted(Body("pack_set_selected", "catalog_index")).Metadata);
    }

    [Fact]
    public void NormalizesCategoricalFields()
    {
        var watch = AssertAccepted(Body("value_surface_engaged", "collection_index", deviceClass: "watch", valueIntent: "collection_overview"));
        Assert.Equal("unknown", watch.DeviceClass);

        var noIntentStored = AssertAccepted(Body("repeat_maintenance_saved", "card_form", acquisitionContext: "bulk", valueIntent: "card_detail"));
        Assert.Null(noIntentStored.AcquisitionContext);
        Assert.Null(noIntentStored.ValueIntent);
        Assert.Equal(new Dictionary<string, object?> { ["catalog_print_id"] = null }, noIntentStored.Metadata);

        var created = AssertAccepted(Body("collection_card_created", "catalog_show", acquisitionContext: "manual", metadata: """{"saveMode":null}"""));
        Assert.Equal("manual", created.AcquisitionContext);
        Assert.Equal(new Dictionary<string, object?> { ["catalog_print_id"] = null, ["save_mode"] = "save" }, created.Metadata);
    }

    [Fact]
    public void StoresIdentifiersAsLowercaseTextAndANullPrintAsNull()
    {
        var normalized = AssertAccepted(Body(
            "repeat_maintenance_saved",
            "card_form",
            metadata: $$"""{"cardId":"{{CardId.ToUpperInvariant()}}","catalogPrintId":null,"quantity":2147483647}"""));

        Assert.Equal(
            new Dictionary<string, object?> { ["card_id"] = CardId, ["catalog_print_id"] = null, ["quantity"] = 2147483647L },
            normalized.Metadata);
    }

    [Theory]
    [InlineData("collection_card_created")]
    [InlineData("repeat_maintenance_saved")]
    public void StoresAnOmittedPrintAsNull(string eventName)
    {
        var normalized = AssertAccepted(Body(eventName, "card_form", metadata: $$"""{"cardId":"{{CardId}}","quantity":2}"""));

        Assert.True(normalized.Metadata.TryGetValue("catalog_print_id", out var print));
        Assert.Null(print);
    }

    [Theory]
    [InlineData("card_form")]
    [InlineData("catalog_show")]
    [InlineData("quick_add")]
    public void StoresTheAddOneSaveModeOnEveryCreationSurface(string surface)
    {
        var normalized = AssertAccepted(Body(
            "collection_card_created",
            surface,
            metadata: $$"""{"cardId":"{{CardId}}","catalogPrintId":"{{PrintId}}","quantity":2,"saveMode":"add_one"}"""));

        Assert.Equal(surface, normalized.Surface);
        Assert.Equal(
            new Dictionary<string, object?> { ["card_id"] = CardId, ["catalog_print_id"] = PrintId, ["quantity"] = 2L, ["save_mode"] = "add_one" },
            normalized.Metadata);
    }

    [Fact]
    public void RecordsAQuickAddAndItsUndo()
    {
        var created = AssertAccepted(Body(
            "collection_card_created",
            "quick_add",
            metadata: $$"""{"cardId":"{{CardId}}","catalogPrintId":"{{PrintId}}","quantity":2,"saveMode":"add_one"}"""));
        Assert.Equal(("collection_card_created", "quick_add", (string?)null), (created.EventName, created.Surface, created.AcquisitionContext));
        Assert.Equal(2L, created.Metadata["quantity"]);
        Assert.Equal("add_one", created.Metadata["save_mode"]);

        var undone = AssertAccepted(Body("collection_add_undone", "quick_add"));
        Assert.Equal(("collection_add_undone", "quick_add", (string?)null, (string?)null), (undone.EventName, undone.Surface, undone.AcquisitionContext, undone.ValueIntent));
        Assert.Empty(undone.Metadata);
    }

    /// <summary>
    /// An undo stores no metadata whatever the body sends, keeps an optional acquisition
    /// context, and stores no value intent.
    /// </summary>
    [Theory]
    [InlineData("quick_add", null, null)]
    [InlineData("catalog_show", "single_card", "single_card")]
    [InlineData("catalog_show", "bulk", null)]
    public void StoresAnUndoWithNoMetadata(string surface, string? acquisitionContext, string? storedContext)
    {
        var normalized = AssertAccepted(Body(
            "collection_add_undone",
            surface,
            acquisitionContext: acquisitionContext,
            valueIntent: "card_detail",
            metadata: $$"""{"cardId":"card-1","catalogPrintId":"{{PrintId}}","quantity":0,"saveMode":"later","setCode":"","sort":"name"}"""));

        Assert.Equal((surface, storedContext, (string?)null), (normalized.Surface, normalized.AcquisitionContext, normalized.ValueIntent));
        Assert.Empty(normalized.Metadata);
    }

    private static AnalyticsProductEventBody Body(
        string? eventName,
        string? surface,
        string? deviceClass = "desktop",
        string? acquisitionContext = null,
        string? valueIntent = null,
        string? metadata = null) =>
        new(eventName, surface, deviceClass, acquisitionContext, valueIntent, metadata is null ? null : Members(JsonElement.Parse(metadata)));

    private static Dictionary<string, JsonElement> Members(JsonElement metadata) =>
        metadata.EnumerateObject().ToDictionary(static member => member.Name, static member => member.Value.Clone(), StringComparer.Ordinal);

    private static void AssertRejected(AnalyticsProductEventBody body, params string[] fieldKeys)
    {
        var rejected = Assert.IsType<AnalyticsProductEventResult.Rejected>(AnalyticsProductEventProductRule.Normalize(body));
        Assert.Equal(fieldKeys, rejected.FieldKeys);
    }

    private static AnalyticsNormalizedProductEvent AssertAccepted(AnalyticsProductEventBody body) =>
        Assert.IsType<AnalyticsProductEventResult.Accepted>(AnalyticsProductEventProductRule.Normalize(body)).Event;

    /// <summary>
    /// A vector's stored metadata as raw JSON per key. The vectors spell an absent
    /// <c>catalog_print_id</c> as the text <c>"nil"</c>, a spelling kept so the fixture files stay
    /// unchanged, while the rule stores JSON null; so only that member maps <c>"nil"</c> to null.
    /// </summary>
    private static SortedDictionary<string, string> StoredMetadata(JsonElement metadata) =>
        new(
            metadata.EnumerateObject().ToDictionary(
                static member => member.Name,
                static member => member.Name == "catalog_print_id" && member.Value.ValueKind == JsonValueKind.String && member.Value.GetString() == "nil"
                    ? "null"
                    : member.Value.GetRawText()),
            StringComparer.Ordinal);

    private static SortedDictionary<string, string> Canonical(IReadOnlyDictionary<string, object?> metadata)
    {
        Assert.All(metadata.Values, static value => Assert.True(value is null or string or long, $"{value} is neither null, text, nor an integer."));
        return new(metadata.ToDictionary(static pair => pair.Key, static pair => JsonSerializer.Serialize(pair.Value)), StringComparer.Ordinal);
    }
}
