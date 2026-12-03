using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>
/// The event registry stays collision-free: every <see cref="LoggerMessageAttribute"/>
/// event id in the server is unique, and every event in the catalog operations block sits
/// in its assigned sub-block.
/// </summary>
public sealed class DiagnosticEventRegistryTests
{
    private static readonly IReadOnlyList<(int Id, string Name, string Method)> Events = typeof(DiagnosticEvents).Assembly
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
        Assert.True(DiagnosticEvents.CatalogOperationsFirstEventId <= DiagnosticEvents.CatalogSupportFirstEventId);
        Assert.True(DiagnosticEvents.CatalogSupportLastEventId < DiagnosticEvents.CatalogRulesSupportFirstEventId);
        Assert.True(DiagnosticEvents.CatalogRulesSupportLastEventId < DiagnosticEvents.CatalogAdminFirstEventId);
        Assert.True(DiagnosticEvents.CatalogAdminLastEventId < DiagnosticEvents.CatalogIngestionFirstEventId);
        Assert.True(DiagnosticEvents.CatalogIngestionLastEventId < DiagnosticEvents.CatalogRecurringFirstEventId);
        Assert.True(DiagnosticEvents.CatalogRecurringLastEventId <= DiagnosticEvents.CatalogOperationsLastEventId);
        Assert.Equal((1500, 1509), (DiagnosticEvents.CatalogSupportFirstEventId, DiagnosticEvents.CatalogSupportLastEventId));
        Assert.Equal((1510, 1519), (DiagnosticEvents.CatalogRulesSupportFirstEventId, DiagnosticEvents.CatalogRulesSupportLastEventId));
        Assert.Equal((1520, 1549, 1550, 1579, 1580, 1599), (
            DiagnosticEvents.CatalogAdminFirstEventId,
            DiagnosticEvents.CatalogAdminLastEventId,
            DiagnosticEvents.CatalogIngestionFirstEventId,
            DiagnosticEvents.CatalogIngestionLastEventId,
            DiagnosticEvents.CatalogRecurringFirstEventId,
            DiagnosticEvents.CatalogRecurringLastEventId));
    }

    [Fact]
    public void EveryCatalogOperationsEventSitsInAnAssignedSubBlock()
    {
        var unassigned = Events
            .Where(static entry =>
                entry.Id is >= DiagnosticEvents.CatalogOperationsFirstEventId and <= DiagnosticEvents.CatalogOperationsLastEventId &&
                entry.Id is not (>= DiagnosticEvents.CatalogSupportFirstEventId and <= DiagnosticEvents.CatalogSupportLastEventId) &&
                entry.Id is not (>= DiagnosticEvents.CatalogRulesSupportFirstEventId and <= DiagnosticEvents.CatalogRulesSupportLastEventId) &&
                entry.Id is not (>= DiagnosticEvents.CatalogAdminFirstEventId and <= DiagnosticEvents.CatalogAdminLastEventId) &&
                entry.Id is not (>= DiagnosticEvents.CatalogIngestionFirstEventId and <= DiagnosticEvents.CatalogIngestionLastEventId) &&
                entry.Id is not (>= DiagnosticEvents.CatalogRecurringFirstEventId and <= DiagnosticEvents.CatalogRecurringLastEventId))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(unassigned);
    }

    [Fact]
    public void AdministratorActionEventsAreDeclaredInTheRegistry()
    {
        var admin = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.CatalogAdminFirstEventId and <= DiagnosticEvents.CatalogAdminLastEventId)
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
            .Where(static entry => entry.Id is >= DiagnosticEvents.CatalogIngestionFirstEventId and <= DiagnosticEvents.CatalogIngestionLastEventId)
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
            Assert.StartsWith(nameof(DiagnosticEvents) + ".", entry.Method, StringComparison.Ordinal));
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
        var parameters = typeof(DiagnosticEvents)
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

        DiagnosticEvents.CatalogShapeRefused(logger, "catalog_shape_mismatch", "column", "v3");
        DiagnosticEvents.CatalogShapeRefused(logger, Hostile, Hostile, Hostile);

        Assert.Equal([1210, 1210], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.Contains(
            "route=migrate outcome=refused reason=catalog_shape_mismatch objectClass=column manifestVersion=v3",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal));
    }

    /// <summary>
    /// Redaction for every catalog operations and jobs event, <c>1500</c>–<c>1699</c>: each value is a number, flag, identity, or a string from the closed set of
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
            "action", "actor", "errorType", "fileName", "phase", "stage", "section", "state", "trigger", "format",
            "parserVersion", "grammarDigest"
        ];
        Type[] valueTypes =
        [
            typeof(bool), typeof(int), typeof(int?), typeof(long), typeof(long?), typeof(double), typeof(Guid), typeof(Guid?)
        ];
        var methods = typeof(DiagnosticEvents)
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
    /// The catalog support sub-block, <c>1500</c>–<c>1509</c>, declares exactly the support
    /// manifest's load and unavailability events, and their wrappers reduce every string to a
    /// token: an unknown file name, format, or reason, a parser version that is not a short
    /// lowercase name, or a grammar digest that is not 64 lowercase hexadecimal digits becomes
    /// <c>unknown</c>, and an absent header value is <c>none</c>.
    /// </summary>
    [Fact]
    public void CatalogSupportEventsAreDeclaredAndReduceHostileValuesToTokens()
    {
        Assert.Equal(
            [(1500, "SupportManifestLoaded"), (1501, "SupportManifestUnavailable")],
            Events
                .Where(static entry => entry.Id is >= DiagnosticEvents.CatalogSupportFirstEventId and <= DiagnosticEvents.CatalogSupportLastEventId)
                .OrderBy(static entry => entry.Id)
                .Select(static entry => (entry.Id, entry.Name)));

        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Catalog");
        const string Hostile = "/srv/seed/secret manifest.jsonl";
        var digest = new string('a', 64);

        DiagnosticEvents.SupportManifestLoaded(logger, "rules_support_manifest.jsonl", "rules-support-manifest-v2", "oracle-parser-2", 3, 3, 1.5);
        DiagnosticEvents.SupportManifestLoaded(logger, Hostile, Hostile, Hostile, 0, 0, 0);
        DiagnosticEvents.SupportManifestUnavailable(logger, "rules_support_manifest.jsonl", "manifest_version_mismatch", "oracle-parser-1", digest, 2);
        DiagnosticEvents.SupportManifestUnavailable(logger, Hostile, Hostile, Hostile, digest.ToUpperInvariant(), 0);
        DiagnosticEvents.SupportManifestUnavailable(logger, "rules_support_manifest.jsonl", "manifest_missing", null, null, 0);

        Assert.Equal([1500, 1500, 1501, 1501, 1501], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal));
        Assert.Contains(
            "route=catalog_support_manifest outcome=loaded fileName=rules_support_manifest.jsonl format=rules-support-manifest-v2 parserVersion=oracle-parser-2 cardCount=3 rowCount=3",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("fileName=unknown format=unknown parserVersion=unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains(
            $"outcome=unavailable fileName=rules_support_manifest.jsonl reason=manifest_version_mismatch parserVersion=oracle-parser-1 grammarDigest={digest}",
            logs.Entries[2].Message,
            StringComparison.Ordinal);
        Assert.Contains("fileName=unknown reason=unknown parserVersion=unknown grammarDigest=unknown", logs.Entries[3].Message, StringComparison.Ordinal);
        Assert.Contains("reason=manifest_missing parserVersion=none grammarDigest=none", logs.Entries[4].Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The rules support snapshot sub-block, <c>1510</c>–<c>1519</c>, declares exactly the built
    /// and failed events, and the failed event reduces its outcome and error type to tokens.
    /// </summary>
    [Fact]
    public void CatalogRulesSupportEventsAreDeclaredAndReduceHostileValuesToTokens()
    {
        Assert.Equal(
            [(1510, "CatalogRulesSupportSnapshotBuilt"), (1511, "CatalogRulesSupportSnapshotFailed")],
            Events
                .Where(static entry => entry.Id is >= DiagnosticEvents.CatalogRulesSupportFirstEventId and <= DiagnosticEvents.CatalogRulesSupportLastEventId)
                .OrderBy(static entry => entry.Id)
                .Select(static entry => (entry.Id, entry.Name)));

        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Catalog");
        const string Hostile = "/srv/seed/secret card.json";
        var importId = Guid.Parse("10000000-0000-0000-0000-000000000002");

        DiagnosticEvents.CatalogRulesSupportSnapshotBuilt(logger, importId, 3, 1.5);
        DiagnosticEvents.CatalogRulesSupportSnapshotFailed(logger, importId, 2, 60, "snapshot_failed", "NpgsqlException", 4);
        DiagnosticEvents.CatalogRulesSupportSnapshotFailed(logger, null, 1, 30, Hostile, Hostile, 0);

        Assert.Equal([1510, 1511, 1511], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.Equal([LogLevel.Information, LogLevel.Error, LogLevel.Error], logs.Entries.Select(static entry => entry.Level));
        Assert.All(logs.Entries, static entry => Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal));
        Assert.Contains(
            $"route=catalog_rules_support_snapshot outcome=built importId={importId} cardCount=3",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            $"outcome=snapshot_failed importId={importId} failureCount=2 backoffSeconds=60 errorType=NpgsqlException",
            logs.Entries[1].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=unknown importId=", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("failureCount=1 backoffSeconds=30 errorType=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Null(logs.Entries[2].Properties["importId"]);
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

        DiagnosticEvents.CatalogAdminImportEnqueued(logger, Hostile, 7, Hostile, true, false, true, false);
        DiagnosticEvents.CatalogAdminImportRejected(logger, DiagnosticEvents.CatalogAdminPublicTransport, [Hostile, "source_kind"]);
        DiagnosticEvents.CatalogAdminImportBodyRefused(logger, DiagnosticEvents.CatalogAdminBrowserTransport, Hostile);
        DiagnosticEvents.CatalogAdminPricingEnqueued(logger, Hostile, 8, true);
        DiagnosticEvents.CatalogAdminPricingRefused(logger, Hostile);
        DiagnosticEvents.CatalogAdminConsoleLoaded(logger, false, true, false);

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
    /// The collection block, <c>1700</c>–<c>1799</c>:
    /// four disjoint sub-blocks inside it, and exactly the declared events, each in the
    /// server's one event registry.
    /// </summary>
    [Fact]
    public void CollectionEventsAreDeclaredInTheirSubBlocks()
    {
        Assert.Equal(1700, DiagnosticEvents.CollectionFirstEventId);
        Assert.Equal(1799, DiagnosticEvents.CollectionLastEventId);
        Assert.True(DiagnosticEvents.CollectionFirstEventId <= DiagnosticEvents.CollectionShapeFirstEventId);
        Assert.True(DiagnosticEvents.CollectionShapeLastEventId < DiagnosticEvents.CollectionMutationFirstEventId);
        Assert.True(DiagnosticEvents.CollectionMutationLastEventId < DiagnosticEvents.CollectionUnavailableFirstEventId);
        Assert.True(DiagnosticEvents.CollectionUnavailableLastEventId <= DiagnosticEvents.CollectionLastEventId);
        Assert.True(DiagnosticEvents.CollectionUnavailableLastEventId < DiagnosticEvents.CollectionImportFirstEventId);
        Assert.True(DiagnosticEvents.CollectionImportLastEventId <= DiagnosticEvents.CollectionLastEventId);

        var collection = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.CollectionFirstEventId and <= DiagnosticEvents.CollectionLastEventId)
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
                (1721, "CollectionUnavailableIncompatible"),
                (1730, "CollectionImportPreviewed"),
                (1731, "CollectionImportApplied"),
                (1732, "CollectionImportRefused")
            ],
            collection);
        Assert.All(collection, static entry => Assert.True(
            entry.Id is >= DiagnosticEvents.CollectionShapeFirstEventId and <= DiagnosticEvents.CollectionShapeLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionMutationFirstEventId and <= DiagnosticEvents.CollectionMutationLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionUnavailableFirstEventId and <= DiagnosticEvents.CollectionUnavailableLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionImportFirstEventId and <= DiagnosticEvents.CollectionImportLastEventId,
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
            "traceId", "route", "outcome", "transport", "kind", "fields", "reason", "objectClass", "manifestVersion", "errorType",
            "skippedCodes", "fileCodes"
        ];
        Type[] valueTypes = [typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1700 and <= 1799 })
            .ToList();
        Assert.Equal(16, methods.Count);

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

        DiagnosticEvents.CollectionShapeCreated(logger, Hostile);
        DiagnosticEvents.CollectionShapeVerified(logger, "v1");
        DiagnosticEvents.CollectionShapeRefused(logger, Hostile, Hostile, Hostile);
        DiagnosticEvents.CollectionShapeOwnershipRefused(logger, "collection_ownership", "v1");
        DiagnosticEvents.CollectionMutationCommitted(logger, Hostile, "create", 2, 0, 3, 1.5);
        DiagnosticEvents.CollectionMutationRejected(logger, DiagnosticEvents.CollectionPublicTransport, Hostile, [Hostile, "quantity"]);
        DiagnosticEvents.CollectionMutationObserverFailed(logger, "delete", new InvalidOperationException(Hostile));
        DiagnosticEvents.CollectionMutationRetried(logger, DiagnosticEvents.CollectionBrowserTransport, "update", 2, Hostile);
        DiagnosticEvents.CollectionMutationRetryExhausted(logger, Hostile, "update", 3);
        DiagnosticEvents.CollectionCardNotFound(logger, DiagnosticEvents.CollectionBrowserTransport, Hostile);
        DiagnosticEvents.CollectionPrintLockBackstopHit(logger, DiagnosticEvents.CollectionPublicTransport, "create");
        DiagnosticEvents.CollectionUnavailable(logger, DiagnosticEvents.CollectionPublicTransport, "absent", "collection_shape_absent");
        DiagnosticEvents.CollectionUnavailable(logger, Hostile, "incompatible", Hostile);

        Assert.Equal(
            [1700, 1701, 1702, 1703, 1710, 1711, 1712, 1713, 1714, 1715, 1716, 1720, 1721],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("outcome=created manifestVersion=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("reason=collection_ownership manifestVersion=v1", logs.Entries[3].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown kind=create copiesAdded=2 copiesRemoved=0 groupSize=3", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("transport=api_v1 kind=unknown fields=quantity,unknown", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("kind=delete errorType=InvalidOperationException", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Contains("transport=app_api kind=update attempt=2 reason=unknown", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=conflict transport=unknown kind=update attempts=3", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("transport=app_api kind=unknown", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("state=absent reason=collection_shape_absent", logs.Entries[11].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown state=incompatible reason=unknown", logs.Entries[12].Message, StringComparison.Ordinal);
    }

    /// <summary>The import events keep only counts and issue-code tokens, each code counted once per occurrence.</summary>
    [Fact]
    public void CollectionImportEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Collection");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";

        DiagnosticEvents.CollectionImportPreviewed(
            logger, false, 83, 80, 3, ["print_not_found", Hostile, "print_not_found"], ["no_importable_rows"], 12.5);
        DiagnosticEvents.CollectionImportApplied(logger, 83, 80, 3, ["invalid_finish"], 120, 40.0);
        DiagnosticEvents.CollectionImportRefused(logger, Hostile, Hostile, 83, 80, 3, ["print_not_found"], [Hostile], 7.0);

        Assert.Equal([1730, 1731, 1732], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains(
            "outcome=incomplete rowsRead=83 importableRows=80 skippedRows=3 skippedCodes=print_not_found:2,unknown:1 fileCodes=no_importable_rows:1",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=committed rowsRead=83 importableRows=80 skippedRows=3 skippedCodes=invalid_finish:1 copiesAdded=120", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=unknown reason=unknown rowsRead=83 importableRows=80 skippedRows=3 skippedCodes=print_not_found:1 fileCodes=unknown:1",
            logs.Entries[2].Message,
            StringComparison.Ordinal);
    }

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

    /// <summary>
    /// The decks block, <c>1800</c>–<c>1899</c>:
    /// three contiguous, disjoint sub-blocks, an unused tail no event may use, and every decks
    /// event inside its sub-blocks.
    /// </summary>
    [Fact]
    public void DecksEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (DiagnosticEvents.DecksPersistenceFirstEventId, DiagnosticEvents.DecksPersistenceLastEventId),
            (DiagnosticEvents.DecksConstructionFirstEventId, DiagnosticEvents.DecksConstructionLastEventId),
            (DiagnosticEvents.DecksImportFirstEventId, DiagnosticEvents.DecksImportLastEventId)
        ];
        Assert.Equal([(1800, 1819), (1820, 1849), (1850, 1879)], subBlocks);
        Assert.Equal((1800, 1899), (DiagnosticEvents.DecksFirstEventId, DiagnosticEvents.DecksLastEventId));

        var outside = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.DecksFirstEventId and <= DiagnosticEvents.DecksLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
    }

    /// <summary>Exactly the declared deck events, each with its fixed id and name.</summary>
    [Fact]
    public void DecksEventsAreDeclaredInTheRegistry()
    {
        var decks = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.DecksFirstEventId and <= DiagnosticEvents.DecksLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (1800, "DeckShapeCreated"),
                (1801, "DeckShapeVerified"),
                (1802, "DeckShapeRefused"),
                (1803, "DeckShapeOwnershipRefused"),
                (1804, "DecksUnavailable"),
                (1820, "DeckCreated"),
                (1821, "DeckUpdated"),
                (1822, "DeckDeleted"),
                (1823, "DeckEntryChanged"),
                (1824, "DeckCommanderChanged"),
                (1825, "DeckConstructionDeadlockRetried"),
                (1850, "DeckImportPreviewed"),
                (1851, "DeckImportApplied"),
                (1852, "DeckImportStale"),
                (1853, "DeckImportIncomplete")
            ],
            decks);
    }

    /// <summary>
    /// Every deck event carries the trace identifier, the outcome, and the elapsed time, and
    /// every other value is a number, a flag, or a string from a closed set of token names:
    /// no source text, file name, card or deck name, note, identifier, or fingerprint can
    /// reach the log through a parameter.
    /// </summary>
    [Fact]
    public void DecksEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "transport", "state", "objectClass", "reason", "manifestVersion", "change",
            "section", "kind", "mode", "source", "operation"
        ];
        Type[] valueTypes = [typeof(bool), typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1800 and <= 1899 })
            .ToList();
        Assert.Equal(15, methods.Count);

        foreach (var method in methods)
        {
            var parameters = method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)).ToList();
            var eventName = method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName;
            Assert.Contains(parameters, static parameter => parameter is { Name: "traceId" });
            Assert.Contains(parameters, static parameter => parameter is { Name: "outcome" });
            Assert.Contains(parameters, static parameter => parameter.Name == "elapsedMs" && parameter.ParameterType == typeof(double));

            foreach (var parameter in parameters)
            {
                var where = $"{eventName}.{parameter.Name}";
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{where} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>The deck wrappers reduce every value outside its closed set to a token.</summary>
    [Fact]
    public void DecksEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Decks");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";

        DiagnosticEvents.DeckShapeCreated(logger, Hostile, 1.5);
        DiagnosticEvents.DeckShapeVerified(logger, "v1", 1.5);
        DiagnosticEvents.DeckShapeRefused(logger, Hostile, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckShapeOwnershipRefused(logger, "decks_ownership", "v1", 1.5);
        DiagnosticEvents.DecksUnavailable(logger, Hostile, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckCreated(logger, true, 1.5);
        DiagnosticEvents.DeckUpdated(logger, 1.5);
        DiagnosticEvents.DeckDeleted(logger, 1.5);
        DiagnosticEvents.DeckEntryChanged(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckCommanderChanged(logger, "designated", 2, 1.5);
        DiagnosticEvents.DeckConstructionDeadlockRetried(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.DeckImportPreviewed(logger, Hostile, Hostile, false, 3, 1, 2, 1.5);
        DiagnosticEvents.DeckImportApplied(logger, "apply", "replace_all", 4, 1, 2, 1.5);
        DiagnosticEvents.DeckImportStale(logger, Hostile, "merge_add", Hostile, 1.5);
        DiagnosticEvents.DeckImportIncomplete(logger, "create", Hostile, 5, 1.5);

        Assert.Equal(
            [1800, 1801, 1802, 1803, 1804, 1820, 1821, 1822, 1823, 1824, 1825, 1850, 1851, 1852, 1853],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("outcome=created manifestVersion=unknown", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("transport=unknown state=unknown objectClass=unknown", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("withImport=True", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("change=unknown section=unknown", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("change=designated commanderCount=2", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=unknown kind=unknown", logs.Entries[10].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=incomplete mode=unknown source=unknown rowCount=3 errorCount=1 warningCount=2",
            logs.Entries[11].Message,
            StringComparison.Ordinal);
        Assert.Contains("operation=apply mode=replace_all inserted=4 updated=1 deleted=2", logs.Entries[12].Message, StringComparison.Ordinal);
        Assert.Contains("operation=unknown mode=merge_add reason=unknown", logs.Entries[13].Message, StringComparison.Ordinal);
        Assert.Contains("operation=create mode=unknown errorCount=5", logs.Entries[14].Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The playtesting block, <c>2100</c>–<c>2199</c>: six contiguous, disjoint sub-blocks
    /// that cover the block, and every playtesting event inside one.
    /// </summary>
    [Fact]
    public void PlaytestingEventsSitInTheirSubBlocks()
    {
        (int First, int Last)[] subBlocks =
        [
            (DiagnosticEvents.PlaytestStoreFirstEventId, DiagnosticEvents.PlaytestStoreLastEventId),
            (DiagnosticEvents.PlaytestCommandFirstEventId, DiagnosticEvents.PlaytestCommandLastEventId),
            (DiagnosticEvents.PlaytestReadinessFirstEventId, DiagnosticEvents.PlaytestReadinessLastEventId),
            (DiagnosticEvents.PlaytestRulesShapeFirstEventId, DiagnosticEvents.PlaytestRulesShapeLastEventId),
            (DiagnosticEvents.PlaytestIngestFirstEventId, DiagnosticEvents.PlaytestIngestLastEventId),
            (DiagnosticEvents.PlaytestCoverageFirstEventId, DiagnosticEvents.PlaytestCoverageLastEventId)
        ];
        Assert.Equal(
            [(2100, 2119), (2120, 2149), (2150, 2169), (2170, 2179), (2180, 2189), (2190, 2199)],
            subBlocks);
        Assert.Equal((2100, 2199), (DiagnosticEvents.PlaytestingFirstEventId, DiagnosticEvents.PlaytestingLastEventId));
        Assert.True(DiagnosticEvents.AnalyticsLastEventId < DiagnosticEvents.PlaytestingFirstEventId);

        var outside = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId)
            .Where(entry => !subBlocks.Any(block => entry.Id >= block.First && entry.Id <= block.Last))
            .Select(static entry => $"{entry.Id} {entry.Method}");

        Assert.Empty(outside);
        Assert.All(
            Events.Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId),
            static entry => Assert.StartsWith(nameof(DiagnosticEvents) + ".", entry.Method, StringComparison.Ordinal));
    }

    /// <summary>Exactly the declared playtesting events, each with its fixed id and name.</summary>
    [Fact]
    public void PlaytestingEventsAreDeclaredInTheRegistry()
    {
        var playtesting = Events
            .Where(static entry => entry.Id is >= DiagnosticEvents.PlaytestingFirstEventId and <= DiagnosticEvents.PlaytestingLastEventId)
            .OrderBy(static entry => entry.Id)
            .Select(static entry => (entry.Id, entry.Name))
            .ToList();

        Assert.Equal(
            [
                (2100, "PlaytestSessionStarted"),
                (2101, "PlaytestSessionEnded"),
                (2102, "PlaytestSessionCapacityRefused"),
                (2103, "PlaytestSessionSweepCompleted"),
                (2120, "PlaytestCommandApplied"),
                (2121, "PlaytestCommandRejected"),
                (2122, "PlaytestCommandConflict"),
                (2123, "PlaytestCommandStale"),
                (2124, "PlaytestCommandReused"),
                (2125, "PlaytestCommandReplayed"),
                (2126, "PlaytestAiAdvanced"),
                (2150, "PlaytestReadinessEvaluated"),
                (2151, "PlaytestRequestRejected"),
                (2152, "PlaytestDependencyUnavailable"),
                (2170, "PlaytestRulesShapeCreated"),
                (2171, "PlaytestRulesShapeVerified"),
                (2172, "PlaytestRulesShapeRefused"),
                (2173, "PlaytestRulesShapeOwnershipRefused"),
                (2174, "PlaytestRulesTextShapeCreated"),
                (2175, "PlaytestRulesTextShapeVerified"),
                (2176, "PlaytestRulesTextShapeRefused"),
                (2177, "PlaytestRulesTextShapeOwnershipRefused"),
                (2180, "RulesIngestCompleted"),
                (2181, "RulesIngestFailed"),
                (2182, "RulesIngestRefused"),
                (2183, "BanlistIngestCompleted"),
                (2184, "BanlistIngestRefused"),
                (2190, "PlaytestCoverageCompleted"),
                (2191, "PlaytestCoverageRefused")
            ],
            playtesting);
    }

    /// <summary>
    /// Every playtesting event carries the trace identifier and the outcome, and every other
    /// value is a number, a flag, a token from a closed set, or a 12-character fingerprint
    /// prefix. No playtesting event carries an identifier of any kind, so no session, deck,
    /// user, card, or action identifier can reach the log through a parameter.
    /// </summary>
    [Fact]
    public void PlaytestingEventsCarryOnlyTokensAndNumbers()
    {
        string[] tokenNames =
        [
            "traceId", "route", "outcome", "reason", "cause", "stopReason", "aiPolicyVersion", "capabilityVersion",
            "fingerprint", "errorCode", "dependency", "state", "objectClass", "sourceKind", "mode"
        ];
        Type[] valueTypes = [typeof(bool), typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 2100 and <= 2199 })
            .ToList();
        Assert.Equal(29, methods.Count);

        foreach (var method in methods)
        {
            var parameters = method.GetParameters().Where(static parameter => parameter.ParameterType != typeof(ILogger)).ToList();
            var eventName = method.GetCustomAttribute<LoggerMessageAttribute>()!.EventName!;
            Assert.Contains(parameters, static parameter => parameter is { Name: "traceId" });
            Assert.Contains(parameters, static parameter => parameter is { Name: "outcome" });

            foreach (var parameter in parameters)
            {
                Assert.True(
                    parameter.ParameterType == typeof(string)
                        ? tokenNames.Contains(parameter.Name, StringComparer.Ordinal)
                        : valueTypes.Contains(parameter.ParameterType),
                    $"{eventName}.{parameter.Name} ({parameter.ParameterType.Name}) is not a token or a number.");
            }
        }
    }

    /// <summary>The playtesting wrappers reduce every value outside its closed set to a token.</summary>
    [Fact]
    public void PlaytestingEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Playtesting");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";
        const string Fingerprint = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        DiagnosticEvents.PlaytestSessionStarted(logger, 3, 1, true, "playtester-ai-policy-v2", Hostile, Fingerprint, 1.5);
        DiagnosticEvents.PlaytestSessionEnded(logger, Hostile, 2, 60.5, Hostile);
        DiagnosticEvents.PlaytestSessionCapacityRefused(logger, 16, 16);
        DiagnosticEvents.PlaytestSessionSweepCompleted(logger, 1, 2, 1.5);
        DiagnosticEvents.PlaytestCommandApplied(logger, "playtest_action", Hostile, 4, Fingerprint.ToUpperInvariant(), 1.5);
        DiagnosticEvents.PlaytestCommandRejected(logger, Hostile, "unexpected_action_args", 1.5);
        DiagnosticEvents.PlaytestCommandRejected(logger, "playtest_advance", Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandConflict(logger, "playtest_action", Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandStale(logger, "playtest_advance", 2, 1.5);
        DiagnosticEvents.PlaytestCommandReused(logger, Hostile, 1.5);
        DiagnosticEvents.PlaytestCommandReplayed(logger, "playtest_action", 1.5);
        DiagnosticEvents.PlaytestAiAdvanced(logger, "ai_failed", 3, Hostile, Hostile, 1.5);
        DiagnosticEvents.PlaytestAiAdvanced(logger, "budget_exhausted", 25, "playtester-ai-policy-v2", null, 1.5);
        DiagnosticEvents.PlaytestReadinessEvaluated(logger, "playtest_start", Hostile, 1, 2, 1.5);
        DiagnosticEvents.PlaytestRequestRejected(logger, "playtest_readiness", Hostile, 1.5);
        DiagnosticEvents.PlaytestDependencyUnavailable(logger, "playtest_read", "rules", Hostile, 1.5);
        DiagnosticEvents.PlaytestRulesShapeCreated(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeVerified(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeRefused(logger, Hostile, Hostile, 1, 1.5);
        DiagnosticEvents.PlaytestRulesShapeOwnershipRefused(logger, "ownership", 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeCreated(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeVerified(logger, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeRefused(logger, Hostile, Hostile, 1, 1.5);
        DiagnosticEvents.PlaytestRulesTextShapeOwnershipRefused(logger, Hostile, 1, 1.5);
        DiagnosticEvents.RulesIngestCompleted(logger, "url", 3000, 120, 0, false, 1.5);
        DiagnosticEvents.RulesIngestCompleted(logger, Hostile, 3000, 120, 2900, true, 1.5);
        DiagnosticEvents.RulesIngestFailed(logger, Hostile, Hostile, 1.5);
        DiagnosticEvents.RulesIngestRefused(logger, "file", "path_refused", 1.5);
        DiagnosticEvents.BanlistIngestCompleted(logger, 80, 2, 1, 3, 1.5);
        DiagnosticEvents.BanlistIngestRefused(logger, Hostile, 1.5);
        DiagnosticEvents.PlaytestCoverageCompleted(logger, "catalog", 500, 40, 7, 1.5);
        DiagnosticEvents.PlaytestCoverageRefused(logger, Hostile, Hostile, 1.5);

        Assert.Equal(
            [
                2100, 2101, 2102, 2103, 2120, 2121, 2121, 2122, 2123, 2124, 2125, 2126, 2126, 2150, 2151, 2152, 2170, 2171,
                2172, 2173, 2174, 2175, 2176, 2177, 2180, 2180, 2181, 2182, 2183, 2184, 2190, 2191
            ],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("0123456789abcdef0", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains(
            "liveCount=3 userLiveCount=1 evicted=True aiPolicyVersion=playtester-ai-policy-v2 capabilityVersion=unknown fingerprint=0123456789ab",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=ended reason=unknown liveCount=2 ageSeconds=60.5 fingerprint=unknown", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("liveCount=16 globalCap=16", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_action outcome=applied stopReason=unknown aiSteps=4 fingerprint=unknown", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("route=unknown outcome=rejected reason=unexpected_action_args", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_advance outcome=rejected reason=unknown", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=conflict cause=unknown", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=stale staleDeckCount=2", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Contains("route=unknown outcome=reused", logs.Entries[9].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=failed stopReason=ai_failed steps=3 aiPolicyVersion=unknown errorCode=unknown",
            logs.Entries[11].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "outcome=advanced stopReason=budget_exhausted steps=25 aiPolicyVersion=playtester-ai-policy-v2 errorCode=none",
            logs.Entries[12].Message,
            StringComparison.Ordinal);
        Assert.Contains("route=playtest_start outcome=unknown tableBlockerCount=1 deckBlockerCount=2", logs.Entries[13].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=rejected reason=unknown", logs.Entries[14].Message, StringComparison.Ordinal);
        Assert.Contains("route=playtest_read outcome=unavailable dependency=rules state=unknown", logs.Entries[15].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=created manifestVersion=1", logs.Entries[16].Message, StringComparison.Ordinal);
        Assert.Contains("reason=database_refused objectClass=unknown manifestVersion=1", logs.Entries[18].Message, StringComparison.Ordinal);
        Assert.Contains("Playtest rules text shape created", logs.Entries[20].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=created manifestVersion=1", logs.Entries[20].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=verified manifestVersion=1", logs.Entries[21].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=refused reason=database_refused objectClass=unknown manifestVersion=1",
            logs.Entries[22].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=refused reason=database_refused manifestVersion=1", logs.Entries[23].Message, StringComparison.Ordinal);
        Assert.Contains(
            "outcome=completed sourceKind=url ruleCount=3000 headingCount=120 textRowCount=0",
            logs.Entries[24].Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "outcome=text_added sourceKind=unknown ruleCount=3000 headingCount=120 textRowCount=2900",
            logs.Entries[25].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=failed sourceKind=unknown reason=unknown", logs.Entries[26].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=refused sourceKind=file reason=path_refused", logs.Entries[27].Message, StringComparison.Ordinal);
        Assert.Contains("entryCount=80 unresolvedCount=2 ambiguousCount=1 categoryCount=3", logs.Entries[28].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=refused reason=unknown", logs.Entries[29].Message, StringComparison.Ordinal);
        Assert.Contains("mode=catalog cardCount=500 unsupportedCount=40 groupCount=7", logs.Entries[30].Message, StringComparison.Ordinal);
        Assert.Contains("mode=unknown reason=unknown", logs.Entries[31].Message, StringComparison.Ordinal);
    }
}
