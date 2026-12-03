using System.Reflection;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>The registry checks for the catalog operations block, 1500–1699: its sub-blocks, administrator actions, ingestion, the catalog shape refusal, and token redaction.</summary>
public sealed partial class DiagnosticEventRegistryTests
{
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
}
