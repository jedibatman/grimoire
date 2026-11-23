using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>
/// The event registry stays collision-free while concurrent lanes add events: every
/// <see cref="LoggerMessageAttribute"/> event id in the server is unique, and every event in
/// the catalog operations block sits in a lane sub-block assigned by task 4.1 or 5.1.
/// </summary>
public sealed class TargetDiagnosticEventRegistryTests
{
    private static readonly IReadOnlyList<(int Id, string Name, string Method)> Events = typeof(TargetDiagnosticEvents).Assembly
        .GetTypes()
        .SelectMany(static type => type.GetMethods(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        .Select(static method => (Method: method, Attribute: method.GetCustomAttribute<LoggerMessageAttribute>()))
        .Where(static entry => entry.Attribute is not null)
        .Select(static entry => (entry.Attribute!.EventId, entry.Attribute.EventName ?? string.Empty, $"{entry.Method.DeclaringType!.Name}.{entry.Method.Name}"))
        .ToList();

    [Fact]
    public void EveryEventIdAndNameIsUnique()
    {
        Assert.NotEmpty(Events);
        Assert.Empty(Events.GroupBy(static entry => entry.Id).Where(static group => group.Count() > 1).Select(static group => group.Key));
        Assert.Empty(Events.GroupBy(static entry => entry.Name).Where(static group => group.Count() > 1).Select(static group => group.Key));
    }

    [Fact]
    public void CatalogSubBlocksAreDisjointAndInsideTheCatalogOperationsBlock()
    {
        Assert.True(TargetDiagnosticEvents.CatalogOperationsFirstEventId <= TargetDiagnosticEvents.CatalogAdminFirstEventId);
        Assert.True(TargetDiagnosticEvents.CatalogAdminLastEventId < TargetDiagnosticEvents.CatalogIngestionFirstEventId);
        Assert.True(TargetDiagnosticEvents.CatalogIngestionLastEventId < TargetDiagnosticEvents.CatalogRecurringFirstEventId);
        Assert.True(TargetDiagnosticEvents.CatalogRecurringLastEventId <= TargetDiagnosticEvents.CatalogOperationsLastEventId);
        Assert.Equal((1520, 1549, 1550, 1579, 1580, 1599), (
            TargetDiagnosticEvents.CatalogAdminFirstEventId,
            TargetDiagnosticEvents.CatalogAdminLastEventId,
            TargetDiagnosticEvents.CatalogIngestionFirstEventId,
            TargetDiagnosticEvents.CatalogIngestionLastEventId,
            TargetDiagnosticEvents.CatalogRecurringFirstEventId,
            TargetDiagnosticEvents.CatalogRecurringLastEventId));
    }

    [Fact]
    public void EveryCatalogOperationsEventSitsInAnAssignedSubBlock()
    {
        var unassigned = Events
            .Where(static entry =>
                entry.Id is >= TargetDiagnosticEvents.CatalogOperationsFirstEventId and <= TargetDiagnosticEvents.CatalogOperationsLastEventId &&
                entry.Id is not (>= TargetDiagnosticEvents.CatalogAdminFirstEventId and <= TargetDiagnosticEvents.CatalogAdminLastEventId) &&
                entry.Id is not (>= TargetDiagnosticEvents.CatalogIngestionFirstEventId and <= TargetDiagnosticEvents.CatalogIngestionLastEventId) &&
                entry.Id is not (>= TargetDiagnosticEvents.CatalogRecurringFirstEventId and <= TargetDiagnosticEvents.CatalogRecurringLastEventId))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(unassigned);
    }

    [Fact]
    public void AdministratorActionEventsAreDeclaredInTheRegistry()
    {
        var admin = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.CatalogAdminFirstEventId and <= TargetDiagnosticEvents.CatalogAdminLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (1520, "CatalogAdminImportEnqueued"),
                (1521, "CatalogAdminImportRejected"),
                (1522, "CatalogAdminImportBodyRefused"),
                (1523, "CatalogAdminPricingEnqueued"),
                (1524, "CatalogAdminPricingRefused"),
                (1525, "CatalogAdminConsoleLoaded")
            ],
            admin);
        Assert.Contains(Events, static entry => entry is { Id: 1610, Name: "JobAdministratorAction" });
    }

    [Fact]
    public void IngestionEventsAreDeclaredInTheRegistry()
    {
        var ingestion = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.CatalogIngestionFirstEventId and <= TargetDiagnosticEvents.CatalogIngestionLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (1550, "CatalogBulkFileDownloaded"),
                (1551, "CatalogBulkFileReused"),
                (1552, "CatalogImportPathRefused"),
                (1553, "CatalogCardSourceStreamed"),
                (1554, "CatalogSeedRefreshCompleted"),
                (1555, "CatalogSeedRefreshFailed"),
                (1556, "CatalogSymbologyCopyUpdated"),
                (1557, "CatalogImportStarted"),
                (1558, "CatalogImportSkipped"),
                (1559, "CatalogImportNoOp"),
                (1560, "CatalogImportCompleted"),
                (1561, "CatalogImportFailed"),
                (1562, "CatalogWriteLockWaitExpired"),
                (1563, "CatalogImportRefused"),
                (1564, "CatalogWriteLockAcquired"),
                (1565, "CatalogBootstrapFailed")
            ],
            ingestion);
        Assert.All(Events.Where(static entry => entry.Id is >= 1500 and <= 1699), static entry =>
            Assert.StartsWith(nameof(TargetDiagnosticEvents) + ".", entry.Method, StringComparison.Ordinal));
    }

    /// <summary>
    /// The catalog shape refusal names the differing object class and the expected manifest
    /// version, and its wrapper reduces every value to a token, so a hostile value never
    /// reaches the log.
    /// </summary>
    [Fact]
    public void TheCatalogShapeRefusalCarriesTheObjectClassAndManifestVersionAsTokens()
    {
        Assert.Contains(Events, static entry => entry is { Id: 1210, Name: "CatalogShapeRefused" });
        var parameters = typeof(TargetDiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Single(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: 1210 })
            .GetParameters()
            .Where(static parameter => parameter.ParameterType != typeof(ILogger))
            .Select(static parameter => (parameter.Name, parameter.ParameterType))
            .ToList();
        Assert.Equal(
            [
                ("traceId", typeof(string)),
                ("route", typeof(string)),
                ("outcome", typeof(string)),
                ("reason", typeof(string)),
                ("objectClass", typeof(string)),
                ("manifestVersion", typeof(string))
            ],
            parameters);

        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Catalog");
        const string Hostile = "Host=db;Password=secret";

        TargetDiagnosticEvents.CatalogShapeRefused(logger, "target_catalog_shape_mismatch", "column", "v3");
        TargetDiagnosticEvents.CatalogShapeRefused(logger, Hostile, Hostile, Hostile);

        Assert.Equal([1210, 1210], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.Contains(
            "route=migrate outcome=refused reason=target_catalog_shape_mismatch objectClass=column manifestVersion=v3",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("reason=target_database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal));
    }

    /// <summary>
    /// Redaction for every catalog operations and jobs event, <c>1500</c>–<c>1699</c> (design
    /// Decision 13): each value is a number, flag, identity, or a string from the closed set of
    /// token names below, which the wrappers reduce to safe tokens or base names. No event can
    /// carry a body, payload, arguments, server-local path, URL, address, credential, or
    /// free-text message.
    /// </summary>
    [Fact]
    public void CatalogAndJobEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "transport", "sourceKind", "fields", "field", "reason", "kind", "queue",
            "action", "actor", "errorType", "fileName", "phase", "stage", "section", "state", "trigger"
        ];
        Type[] valueTypes =
        [
            typeof(bool), typeof(int), typeof(int?), typeof(long), typeof(long?), typeof(double), typeof(Guid), typeof(Guid?)
        ];
        var methods = typeof(TargetDiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1500 and <= 1699 })
            .ToList();
        Assert.NotEmpty(methods);

        foreach (var method in methods)
        {
            foreach (var parameter in method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)))
            {
                var where = $"{method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName}.{parameter.Name}";
                Assert.False(typeof(Exception).IsAssignableFrom(parameter.ParameterType), where);
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{where} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>
    /// The administrator wrappers reduce every string to a token: an unknown transport or a
    /// path-like source kind or field becomes <c>unknown</c>, so a hostile value never reaches
    /// the log.
    /// </summary>
    [Fact]
    public void AdministratorEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Catalog");
        const string Hostile = "/srv/imports/secret cards.json";

        TargetDiagnosticEvents.CatalogAdminImportEnqueued(logger, Hostile, 7, Hostile, true, false, true, false);
        TargetDiagnosticEvents.CatalogAdminImportRejected(logger, TargetDiagnosticEvents.CatalogAdminPublicTransport, [Hostile, "source_kind"]);
        TargetDiagnosticEvents.CatalogAdminImportBodyRefused(logger, TargetDiagnosticEvents.CatalogAdminBrowserTransport, Hostile);
        TargetDiagnosticEvents.CatalogAdminPricingEnqueued(logger, Hostile, 8, true);
        TargetDiagnosticEvents.CatalogAdminPricingRefused(logger, Hostile);
        TargetDiagnosticEvents.CatalogAdminConsoleLoaded(logger, false, true, false);

        Assert.Equal([1520, 1521, 1522, 1523, 1524, 1525], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal));
        Assert.Contains("transport=unknown jobId=7 sourceKind=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("transport=api_v1 fields=source_kind,unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("transport=app_api reason=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=conflict transport=unknown jobId=8", logs.Entries[3].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=not_ready transport=unknown", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=degraded", logs.Entries[5].Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The collection block, <c>1700</c>–<c>1799</c> (migrate-collection design Decision 12):
    /// three disjoint sub-blocks inside it, and exactly the declared events, each in the
    /// server's one event registry.
    /// </summary>
    [Fact]
    public void CollectionEventsAreDeclaredInTheirSubBlocks()
    {
        Assert.Equal(1700, TargetDiagnosticEvents.CollectionFirstEventId);
        Assert.Equal(1799, TargetDiagnosticEvents.CollectionLastEventId);
        Assert.True(TargetDiagnosticEvents.CollectionFirstEventId <= TargetDiagnosticEvents.CollectionShapeFirstEventId);
        Assert.True(TargetDiagnosticEvents.CollectionShapeLastEventId < TargetDiagnosticEvents.CollectionMutationFirstEventId);
        Assert.True(TargetDiagnosticEvents.CollectionMutationLastEventId < TargetDiagnosticEvents.CollectionUnavailableFirstEventId);
        Assert.True(TargetDiagnosticEvents.CollectionUnavailableLastEventId <= TargetDiagnosticEvents.CollectionLastEventId);

        var collection = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.CollectionFirstEventId and <= TargetDiagnosticEvents.CollectionLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();
        Assert.Equal(
            [
                (1700, "CollectionShapeCreated"),
                (1701, "CollectionShapeVerified"),
                (1702, "CollectionShapeRefused"),
                (1703, "CollectionShapeOwnershipRefused"),
                (1710, "CollectionMutationCommitted"),
                (1711, "CollectionMutationRejected"),
                (1712, "CollectionMutationObserverFailed"),
                (1713, "CollectionMutationRetried"),
                (1714, "CollectionMutationRetryExhausted"),
                (1715, "CollectionCardNotFound"),
                (1716, "CollectionPrintLockBackstopHit"),
                (1720, "CollectionUnavailableAbsent"),
                (1721, "CollectionUnavailableIncompatible")
            ],
            collection);
        Assert.All(collection, static entry => Assert.True(
            entry.Id is >= TargetDiagnosticEvents.CollectionShapeFirstEventId and <= TargetDiagnosticEvents.CollectionShapeLastEventId ||
            entry.Id is >= TargetDiagnosticEvents.CollectionMutationFirstEventId and <= TargetDiagnosticEvents.CollectionMutationLastEventId ||
            entry.Id is >= TargetDiagnosticEvents.CollectionUnavailableFirstEventId and <= TargetDiagnosticEvents.CollectionUnavailableLastEventId,
            $"{entry.Name} ({entry.Id}) is outside the collection sub-blocks."));
    }

    /// <summary>
    /// Every collection event value is a number or a string from a closed set of token names:
    /// no card name, set code, collector number, note, owner, or request body can reach the
    /// log through a parameter.
    /// </summary>
    [Fact]
    public void CollectionEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "transport", "kind", "fields", "reason", "objectClass", "manifestVersion", "errorType"
        ];
        Type[] valueTypes = [typeof(int), typeof(double)];
        var methods = typeof(TargetDiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1700 and <= 1799 })
            .ToList();
        Assert.Equal(13, methods.Count);

        foreach (var method in methods)
        {
            foreach (var parameter in method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)))
            {
                var where = $"{method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName}.{parameter.Name}";
                Assert.False(typeof(Exception).IsAssignableFrom(parameter.ParameterType), where);
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{where} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>The collection wrappers reduce every hostile string to a token.</summary>
    [Fact]
    public void CollectionEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Collection");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";

        TargetDiagnosticEvents.CollectionShapeCreated(logger, Hostile);
        TargetDiagnosticEvents.CollectionShapeVerified(logger, "v1");
        TargetDiagnosticEvents.CollectionShapeRefused(logger, Hostile, Hostile, Hostile);
        TargetDiagnosticEvents.CollectionShapeOwnershipRefused(logger, "target_collection_ownership", "v1");
        TargetDiagnosticEvents.CollectionMutationCommitted(logger, Hostile, "create", 2, 0, 3, 1.5);
        TargetDiagnosticEvents.CollectionMutationRejected(logger, TargetDiagnosticEvents.CollectionPublicTransport, Hostile, [Hostile, "quantity"]);
        TargetDiagnosticEvents.CollectionMutationObserverFailed(logger, "delete", new InvalidOperationException(Hostile));
        TargetDiagnosticEvents.CollectionMutationRetried(logger, TargetDiagnosticEvents.CollectionBrowserTransport, "update", 2, Hostile);
        TargetDiagnosticEvents.CollectionMutationRetryExhausted(logger, Hostile, "update", 3);
        TargetDiagnosticEvents.CollectionCardNotFound(logger, TargetDiagnosticEvents.CollectionBrowserTransport, Hostile);
        TargetDiagnosticEvents.CollectionPrintLockBackstopHit(logger, TargetDiagnosticEvents.CollectionPublicTransport, "create");
        TargetDiagnosticEvents.CollectionUnavailable(logger, TargetDiagnosticEvents.CollectionPublicTransport, "absent", "collection_shape_absent");
        TargetDiagnosticEvents.CollectionUnavailable(logger, Hostile, "incompatible", Hostile);

        Assert.Equal(
            [1700, 1701, 1702, 1703, 1710, 1711, 1712, 1713, 1714, 1715, 1716, 1720, 1721],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("outcome=created manifestVersion=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("reason=target_database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("reason=target_collection_ownership manifestVersion=v1", logs.Entries[3].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown kind=create copiesAdded=2 copiesRemoved=0 groupSize=3", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("transport=api_v1 kind=unknown fields=quantity,unknown", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("kind=delete errorType=InvalidOperationException", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Contains("transport=app_api kind=update attempt=2 reason=unknown", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=conflict transport=unknown kind=update attempts=3", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("transport=app_api kind=unknown", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("state=absent reason=collection_shape_absent", logs.Entries[11].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown state=incompatible reason=unknown", logs.Entries[12].Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The analytics block, <c>2000</c>–<c>2099</c> (migrate-analytics design Decision 17):
    /// seven contiguous, disjoint sub-blocks, a reserved tail no event may use, and every
    /// analytics event inside its sub-blocks.
    /// </summary>
    [Fact]
    public void AnalyticsEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (TargetDiagnosticEvents.AnalyticsShapeFirstEventId, TargetDiagnosticEvents.AnalyticsShapeLastEventId),
            (TargetDiagnosticEvents.AnalyticsCaptureFirstEventId, TargetDiagnosticEvents.AnalyticsCaptureLastEventId),
            (TargetDiagnosticEvents.AnalyticsDashboardFirstEventId, TargetDiagnosticEvents.AnalyticsDashboardLastEventId),
            (TargetDiagnosticEvents.AnalyticsProductEventFirstEventId, TargetDiagnosticEvents.AnalyticsProductEventLastEventId),
            (TargetDiagnosticEvents.AnalyticsProductAccessFirstEventId, TargetDiagnosticEvents.AnalyticsProductAccessLastEventId),
            (TargetDiagnosticEvents.AnalyticsUsageFirstEventId, TargetDiagnosticEvents.AnalyticsUsageLastEventId),
            (TargetDiagnosticEvents.AnalyticsGrantFirstEventId, TargetDiagnosticEvents.AnalyticsGrantLastEventId)
        ];
        Assert.Equal(
            [(2000, 2009), (2010, 2029), (2030, 2039), (2040, 2049), (2050, 2059), (2060, 2069), (2070, 2079)],
            subBlocks);
        Assert.Equal((2000, 2099), (TargetDiagnosticEvents.AnalyticsFirstEventId, TargetDiagnosticEvents.AnalyticsLastEventId));

        var outside = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.AnalyticsFirstEventId and <= TargetDiagnosticEvents.AnalyticsLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
    }

    /// <summary>
    /// The decks block, <c>1800</c>–<c>1899</c> (migrate-decks-and-import design Decision 14):
    /// three contiguous, disjoint sub-blocks, an unused tail no event may use, and every decks
    /// event inside its sub-blocks.
    /// </summary>
    [Fact]
    public void DecksEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (TargetDiagnosticEvents.DecksPersistenceFirstEventId, TargetDiagnosticEvents.DecksPersistenceLastEventId),
            (TargetDiagnosticEvents.DecksConstructionFirstEventId, TargetDiagnosticEvents.DecksConstructionLastEventId),
            (TargetDiagnosticEvents.DecksImportFirstEventId, TargetDiagnosticEvents.DecksImportLastEventId)
        ];
        Assert.Equal([(1800, 1819), (1820, 1849), (1850, 1879)], subBlocks);
        Assert.Equal((1800, 1899), (TargetDiagnosticEvents.DecksFirstEventId, TargetDiagnosticEvents.DecksLastEventId));

        var outside = Events
            .Where(static entry => entry.Id is >= TargetDiagnosticEvents.DecksFirstEventId and <= TargetDiagnosticEvents.DecksLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
    }
}
