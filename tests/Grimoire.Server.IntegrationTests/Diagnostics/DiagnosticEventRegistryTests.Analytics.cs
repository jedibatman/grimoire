using System.Reflection;
using Grimoire.Server.Features.Analytics.Internal.Rules;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>The registry checks for the analytics block, 2000–2099.</summary>
public sealed partial class DiagnosticEventRegistryTests
{
    /// <summary>
    /// The analytics block, <c>2000</c>–<c>2099</c>:
    /// seven contiguous, disjoint sub-blocks, a reserved tail no event may use, and every
    /// analytics event inside its sub-blocks.
    /// </summary>
    [Fact]
    public void AnalyticsEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (DiagnosticEvents.AnalyticsShapeFirstEventId, DiagnosticEvents.AnalyticsShapeLastEventId),
            (DiagnosticEvents.AnalyticsCaptureFirstEventId, DiagnosticEvents.AnalyticsCaptureLastEventId),
            (DiagnosticEvents.AnalyticsDashboardFirstEventId, DiagnosticEvents.AnalyticsDashboardLastEventId),
            (DiagnosticEvents.AnalyticsProductEventFirstEventId, DiagnosticEvents.AnalyticsProductEventLastEventId),
            (DiagnosticEvents.AnalyticsProductAccessFirstEventId, DiagnosticEvents.AnalyticsProductAccessLastEventId),
            (DiagnosticEvents.AnalyticsUsageFirstEventId, DiagnosticEvents.AnalyticsUsageLastEventId),
            (DiagnosticEvents.AnalyticsGrantFirstEventId, DiagnosticEvents.AnalyticsGrantLastEventId)
        ];
        Assert.Equal(
            [(2000, 2009), (2010, 2029), (2030, 2039), (2040, 2049), (2050, 2059), (2060, 2069), (2070, 2079)],
            subBlocks);
        Assert.Equal((2000, 2099), (DiagnosticEvents.AnalyticsFirstEventId, DiagnosticEvents.AnalyticsLastEventId));

        var outside = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.AnalyticsFirstEventId and <= DiagnosticEvents.AnalyticsLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
    }

    /// <summary>Exactly the declared analytics events, each with its fixed id and name.</summary>
    [Fact]
    public void AnalyticsEventsAreDeclaredInTheRegistry()
    {
        var analytics = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.AnalyticsFirstEventId and <= DiagnosticEvents.AnalyticsLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (2000, "AnalyticsShapeCreated"),
                (2001, "AnalyticsShapeVerified"),
                (2002, "AnalyticsShapeRefused"),
                (2003, "AnalyticsShapeOwnershipRefused"),
                (2010, "AnalyticsSnapshotCaptured"),
                (2011, "AnalyticsSnapshotDeduplicated"),
                (2012, "AnalyticsSnapshotCaptureFailed"),
                (2013, "AnalyticsSnapshotCaptureSkipped"),
                (2014, "AnalyticsSnapshotRetryEnqueued"),
                (2015, "AnalyticsSnapshotRetryEnqueueFailed"),
                (2016, "AnalyticsSnapshotRetryExpired"),
                (2017, "AnalyticsSnapshotRetryUserMissing"),
                (2030, "AnalyticsDashboardLoaded"),
                (2031, "AnalyticsDashboardLoadFailed"),
                (2040, "AnalyticsProductEventRecorded"),
                (2041, "AnalyticsProductEventRejected"),
                (2042, "AnalyticsProductEventsUnavailable"),
                (2050, "AnalyticsProductAccessLookedUp"),
                (2051, "AnalyticsProductAccessUpdated"),
                (2060, "AnalyticsUsageSourceFailed"),
                (2070, "AnalyticsGrantGranted"),
                (2071, "AnalyticsGrantUnchanged"),
                (2072, "AnalyticsGrantUserNotFound")
            ],
            analytics);
    }

    /// <summary>
    /// Every analytics event carries the trace identifier and the outcome, and every other
    /// value is a number, a flag, a token from a closed set, or the formatted snapshot date.
    /// Only the product-access update and the two <c>grant-analytics</c> outcomes that found
    /// a user carry an identifier, and it is an internal user identifier: no email, card
    /// field, amount, metadata value, or owner of a snapshot or event can reach the log
    /// through a parameter.
    /// </summary>
    [Fact]
    public void AnalyticsEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "reason", "objectClass", "manifestVersion", "source", "stage", "state",
            "snapshotDate", "errorType", "snapshotStatus", "eventName", "surface", "deviceClass", "acquisitionContext",
            "valueIntent", "fieldKeys", "productTier"
        ];
        Type[] valueTypes = [typeof(bool), typeof(bool?), typeof(int), typeof(double)];
        (string Event, string Parameter)[] identifiers =
        [
            ("AnalyticsProductAccessUpdated", "actorUserId"),
            ("AnalyticsProductAccessUpdated", "userId"),
            ("AnalyticsGrantGranted", "userId"),
            ("AnalyticsGrantUnchanged", "userId")
        ];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 2000 and <= 2099 })
            .ToList();
        Assert.Equal(23, methods.Count);

        var seenIdentifiers = new List<(string Event, string Parameter)>();
        foreach (var method in methods)
        {
            var parameters = method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)).ToList();
            var eventName = method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName!;
            Assert.Contains(parameters, static parameter => parameter is { Name: "traceId" });
            Assert.Contains(parameters, static parameter => parameter is { Name: "outcome" });

            foreach (var parameter in parameters)
            {
                var where = $"{eventName}.{parameter.Name}";
                if (parameter.ParameterType == typeof(Guid) || parameter.ParameterType == typeof(Guid?))
                {
                    seenIdentifiers.Add((eventName, parameter.Name!));
                    continue;
                }

                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{where} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }

        Assert.Equal(identifiers.Order(), seenIdentifiers.Order());
    }

    /// <summary>
    /// Every event name and surface the product-event rule accepts is logged as itself, so the
    /// recorded event's token arrays and the rule's vocabulary change together.
    /// </summary>
    [Fact]
    public void AnalyticsProductEventRecordedLogsEveryAcceptedEventAndSurface()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Analytics");
        var accepted = AnalyticsProductEventVocabulary.AllowedSurfaces
            .SelectMany(static pair => pair.Value.Select(surface => (EventName: pair.Key, Surface: surface)))
            .OrderBy(static pair => pair.EventName, StringComparer.Ordinal)
            .ThenBy(static pair => pair.Surface, StringComparer.Ordinal)
            .ToList();
        Assert.Contains(("collection_add_undone", "quick_add"), accepted);
        Assert.Contains(("collection_add_undone", "catalog_show"), accepted);
        Assert.Contains(("collection_card_created", "quick_add"), accepted);

        foreach (var (eventName, surface) in accepted)
        {
            DiagnosticEvents.AnalyticsProductEventRecorded(logger, eventName, surface, "desktop", null, null, 1.5);
        }

        Assert.Equal(
            accepted.Select(static pair => $"eventName={pair.EventName} surface={pair.Surface} "),
            logs.Entries.Select(static entry =>
            {
                var start = entry.Message.IndexOf("eventName=", StringComparison.Ordinal);
                var end = entry.Message.IndexOf("deviceClass=", StringComparison.Ordinal);
                return entry.Message[start..end];
            }));
    }

    /// <summary>The analytics wrappers reduce every value outside its closed set to a token.</summary>
    [Fact]
    public void AnalyticsEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Analytics");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";
        var date = new DateOnly(2026, 11, 24);
        var actor = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var user = Guid.Parse("22222222-2222-4222-8222-222222222222");

        DiagnosticEvents.AnalyticsShapeCreated(logger, Hostile, 1.5);
        DiagnosticEvents.AnalyticsShapeVerified(logger, "v1", 1.5);
        DiagnosticEvents.AnalyticsShapeRefused(logger, Hostile, Hostile, Hostile, 1.5);
        DiagnosticEvents.AnalyticsShapeOwnershipRefused(logger, "analytics_ownership", "v1", 1.5);
        DiagnosticEvents.AnalyticsSnapshotCaptured(logger, "collection_create", date, 3, 1.5);
        DiagnosticEvents.AnalyticsSnapshotDeduplicated(logger, Hostile, date, 3, 1.5);
        DiagnosticEvents.AnalyticsSnapshotCaptureFailed(logger, "analytics_page", "collection-unavailable", date, 0, "NpgsqlException", 1.5);
        DiagnosticEvents.AnalyticsSnapshotCaptureSkipped(logger, "collection_update", Hostile, date, 0, 1.5);
        DiagnosticEvents.AnalyticsSnapshotRetryEnqueued(logger, "collection_delete", date, 0, 1.5);
        DiagnosticEvents.AnalyticsSnapshotRetryEnqueueFailed(logger, "collection_delete", date, 0, Hostile, 1.5);
        DiagnosticEvents.AnalyticsSnapshotRetryExpired(logger, "collection_update", date, 0, 1.5);
        DiagnosticEvents.AnalyticsSnapshotRetryUserMissing(logger, "collection_update", date, 0, 1.5);
        DiagnosticEvents.AnalyticsDashboardLoaded(logger, "present", 30, 1.5);
        DiagnosticEvents.AnalyticsDashboardLoadFailed(logger, Hostile, 1.5);
        DiagnosticEvents.AnalyticsProductEventRecorded(logger, "pack_set_selected", "catalog_index", Hostile, "pack", null, 1.5);
        DiagnosticEvents.AnalyticsProductEventRejected(logger, "validation", ["surface", Hostile, "setCode", "surface"], 1.5);
        DiagnosticEvents.AnalyticsProductEventsUnavailable(logger, "absent", 1.5);
        DiagnosticEvents.AnalyticsProductAccessLookedUp(logger, Hostile, 1.5);
        DiagnosticEvents.AnalyticsProductAccessUpdated(logger, "updated", actor, user, Hostile, false, true, 1.5);
        DiagnosticEvents.AnalyticsProductAccessUpdated(logger, "user_not_found", actor, null, null, null, false, 1.5);
        DiagnosticEvents.AnalyticsUsageSourceFailed(logger, "product_events", "timed_out", 250.5);
        DiagnosticEvents.AnalyticsGrantGranted(logger, user, 1.5);
        DiagnosticEvents.AnalyticsGrantUnchanged(logger, user, 1.5);
        DiagnosticEvents.AnalyticsGrantUserNotFound(logger, 1.5);

        Assert.Equal(
            [
                2000, 2001, 2002, 2003, 2010, 2011, 2012, 2013, 2014, 2015, 2016, 2017, 2030, 2031, 2040, 2041, 2042,
                2050, 2051, 2051, 2060, 2070, 2071, 2072
            ],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("outcome=created manifestVersion=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=captured source=collection_create snapshotDate=2026-11-24 groupCount=3",
            logs.Entries[4].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=deduplicated source=unknown", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains(
            "source=analytics_page stage=collection-unavailable snapshotDate=2026-11-24 groupCount=0 errorType=NpgsqlException",
            logs.Entries[6].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=skipped source=collection_update state=unknown", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=enqueue_failed source=collection_delete", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("errorType=unknown", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=user-missing", logs.Entries[11].Message, StringComparison.Ordinal);
        Assert.Contains("snapshotStatus=present historyLength=30", logs.Entries[12].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=failed stage=unknown", logs.Entries[13].Message, StringComparison.Ordinal);
        Assert.Contains(
            "eventName=pack_set_selected surface=catalog_index deviceClass=unknown acquisitionContext=pack valueIntent=none",
            logs.Entries[14].Message,
            StringComparison.Ordinal);
        Assert.Contains("reason=validation fieldKeys=setCode,surface,unknown", logs.Entries[15].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=unavailable state=absent", logs.Entries[16].Message, StringComparison.Ordinal);
        Assert.Contains("route=admin_product_access outcome=unknown", logs.Entries[17].Message, StringComparison.Ordinal);
        Assert.Contains(
            $"outcome=updated actorUserId={actor} userId={user} productTier=unknown isAdministrator=False actorAdministratorRemoved=True",
            logs.Entries[18].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            $"outcome=user_not_found actorUserId={actor} userId= productTier=none isAdministrator= actorAdministratorRemoved=False",
            logs.Entries[19].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=timed_out source=product_events", logs.Entries[20].Message, StringComparison.Ordinal);
        Assert.Contains($"route=grant_analytics outcome=granted userId={user}", logs.Entries[21].Message, StringComparison.Ordinal);
        Assert.Contains("route=grant_analytics outcome=user_not_found", logs.Entries[23].Message, StringComparison.Ordinal);
    }
}
