namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>
/// Identifies target log events by category, event id, and event name together, so
/// an unrelated provider reusing an id cannot satisfy an assertion.
/// </summary>
internal static class TargetLogEvents
{
    public const string RequestCompletionCategory =
        "Grimoire.Server.Infrastructure.Diagnostics.TargetRequestCompletionMiddleware";

    public const string InspectionCategory =
        "Grimoire.Server.Infrastructure.Persistence.LegacyCatalog.LegacyCatalogInspectionRunner";

    public static bool IsRequestCompleted(CapturedLogEntry entry)
    {
        return Matches(entry, RequestCompletionCategory, 1000, "RequestCompleted");
    }

    public static bool IsRequestFailed(CapturedLogEntry entry)
    {
        return Matches(entry, RequestCompletionCategory, 1001, "RequestFailed");
    }

    public static bool IsInspectionRecorded(CapturedLogEntry entry)
    {
        return Matches(entry, InspectionCategory, 1300, "LegacyInspectionRecorded");
    }

    public static bool IsInspectionRefused(CapturedLogEntry entry)
    {
        return Matches(entry, InspectionCategory, 1301, "LegacyInspectionRefused");
    }

    private static bool Matches(
        CapturedLogEntry entry,
        string category,
        int eventId,
        string eventName)
    {
        ArgumentNullException.ThrowIfNull(entry);

        return entry.Category == category &&
               entry.EventId.Id == eventId &&
               entry.EventId.Name == eventName;
    }
}
