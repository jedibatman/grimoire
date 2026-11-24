using System.Text.Json;

namespace Grimoire.Server.Features.Analytics.Internal.Http.Events;

/// <summary>
/// <c>POST /app-api/analytics/events</c>: one product event, answered <c>204</c>. The owner is
/// always the current user; any owner member in the body is ignored. The route reads the
/// body itself (at most 4 KiB, otherwise <c>413</c>), so a member of the wrong JSON type is
/// refused under its own field key rather than as an unreadable body; this record documents
/// the schema.
/// </summary>
/// <param name="EventName">One of the five vocabulary events.</param>
/// <param name="Surface">A surface the event allows.</param>
/// <param name="DeviceClass"><c>mobile</c>, <c>tablet</c>, or <c>desktop</c>; any other value is stored as <c>unknown</c>.</param>
/// <param name="AcquisitionContext"><c>single_card</c>, <c>pack</c>, or <c>manual</c>; required by some events.</param>
/// <param name="ValueIntent"><c>collection_overview</c>, <c>highest_value_sort</c>, or <c>card_detail</c>; required by <c>value_surface_engaged</c>.</param>
/// <param name="Metadata">
/// The event's typed members: <c>from</c>, <c>setCode</c>, <c>cardId</c>,
/// <c>catalogPrintId</c>, <c>quantity</c>, <c>saveMode</c>, and <c>sort</c>, each only where
/// its event applies it. Unknown members are dropped.
/// </param>
internal sealed record AnalyticsProductEventRequest(
    string? EventName,
    string? Surface,
    string? DeviceClass,
    string? AcquisitionContext,
    string? ValueIntent,
    IReadOnlyDictionary<string, JsonElement>? Metadata);
