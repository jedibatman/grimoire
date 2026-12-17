using System.Reflection;
using System.Text;
using Grimoire.Server.Features.Catalog.Contracts;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Infrastructure.Diagnostics;
using Microsoft.Extensions.Logging;

namespace Grimoire.Server.IntegrationTests.Diagnostics;

/// <summary>The registry checks for the collection block, 1700–1799.</summary>
public sealed partial class DiagnosticEventRegistryTests
{
    /// <summary>
    /// The collection block, <c>1700</c>–<c>1799</c>:
    /// six disjoint sub-blocks inside it, and exactly the declared events, each in the
    /// server's one event registry. In the portability sub-block, <c>1750</c> and <c>1751</c>
    /// are the export events, <c>1752</c> to <c>1754</c> the backup import events, and
    /// <c>1755</c>–<c>1759</c> stay reserved.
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
        Assert.Equal((1740, 1749), (DiagnosticEvents.CollectionLookupFirstEventId, DiagnosticEvents.CollectionLookupLastEventId));
        Assert.True(DiagnosticEvents.CollectionImportLastEventId < DiagnosticEvents.CollectionLookupFirstEventId);
        Assert.True(DiagnosticEvents.CollectionLookupLastEventId <= DiagnosticEvents.CollectionLastEventId);
        Assert.Equal((1750, 1759), (DiagnosticEvents.CollectionPortabilityFirstEventId, DiagnosticEvents.CollectionPortabilityLastEventId));
        Assert.True(DiagnosticEvents.CollectionLookupLastEventId < DiagnosticEvents.CollectionPortabilityFirstEventId);
        Assert.True(DiagnosticEvents.CollectionPortabilityLastEventId <= DiagnosticEvents.CollectionLastEventId);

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
                (1732, "CollectionImportRefused"),
                (1740, "CollectionAddUndone"),
                (1741, "CollectionLookupRefused"),
                (1750, "CollectionExported"),
                (1751, "CollectionExportAborted"),
                (1752, "CollectionBackupPreviewed"),
                (1753, "CollectionBackupApplied"),
                (1754, "CollectionBackupRefused")
            ],
            collection);
        Assert.All(collection, static entry => Assert.True(
            entry.Id is >= DiagnosticEvents.CollectionShapeFirstEventId and <= DiagnosticEvents.CollectionShapeLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionMutationFirstEventId and <= DiagnosticEvents.CollectionMutationLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionUnavailableFirstEventId and <= DiagnosticEvents.CollectionUnavailableLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionImportFirstEventId and <= DiagnosticEvents.CollectionImportLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionLookupFirstEventId and <= DiagnosticEvents.CollectionLookupLastEventId ||
            entry.Id is >= DiagnosticEvents.CollectionPortabilityFirstEventId and <= DiagnosticEvents.CollectionPortabilityLastEventId,
            $"{entry.Name} ({entry.Id}) is outside the collection sub-blocks."));
        Assert.DoesNotContain(collection, static entry => entry.Id is >= 1755 and <= 1759);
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
            "skippedCodes", "fileCodes", "format", "mode", "issueCodes", "account", "ids"
        ];
        Type[] valueTypes = [typeof(int), typeof(double)];
        var methods = typeof(DiagnosticEvents)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(static method => method.GetCustomAttribute<LoggerMessageAttribute>() is { EventId: >= 1700 and <= 1799 })
            .ToList();
        Assert.Equal(23, methods.Count);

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
    /// A lookup refusal keeps only its route token and the refused field keys, never the
    /// submitted text, and an add undo only its counts.
    /// </summary>
    [Fact]
    public void CollectionLookupEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Collection");
        const string Hostile = "Host=db;Password=secret Lightning Bolt";

        DiagnosticEvents.CollectionLookupRefused(logger, "list", ["q"]);
        DiagnosticEvents.CollectionLookupRefused(logger, "owned_counts", ["oracle_card_ids", "oracle_card_ids"]);
        DiagnosticEvents.CollectionLookupRefused(logger, Hostile, [Hostile, "q"]);
        DiagnosticEvents.CollectionLookupRefused(logger, "undo_add", ["copy_ids"]);
        DiagnosticEvents.CollectionAddUndone(logger, 3, 1, 1, 1, 4.5);

        Assert.Equal([1741, 1741, 1741, 1741, 1740], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.Equal(LogLevel.Information, entry.Level);
            Assert.DoesNotContain("secret", entry.SearchableText, StringComparison.Ordinal);
            Assert.DoesNotContain("Lightning", entry.SearchableText, StringComparison.Ordinal);
        });
        Assert.Contains("route=list outcome=refused fields=q", logs.Entries[0].Message, StringComparison.Ordinal);
        Assert.Contains("route=owned_counts outcome=refused fields=oracle_card_ids", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("route=unknown outcome=refused fields=q,unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("route=undo_add outcome=refused fields=copy_ids", logs.Entries[3].Message, StringComparison.Ordinal);
        Assert.Contains(
            "route=undo_add outcome=undone requestedCopies=3 removedCopies=1 changedCopies=1 missingCopies=1 elapsedMs=4.5",
            logs.Entries[4].Message,
            StringComparison.Ordinal);
    }

    private static readonly string[] ExportSecrets = ["secret", "Lightning", "STA", "105", "binder", "1d3f5b79"];

    /// <summary>
    /// The export events carry the format, the transport, and the reason as tokens and the
    /// copies and elapsed time as numbers: never a name, set code, collector number, note, or id.
    /// </summary>
    [Fact]
    public void CollectionExportEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Collection");
        const string Hostile = "Host=db;Password=secret Lightning Bolt STA 105 trade binder 1d3f5b79-2a4c-4e6a-8b0d-2f4a6c8e0b11";

        DiagnosticEvents.CollectionExported(logger, "grimoire-backup", DiagnosticEvents.CollectionPublicTransport, 2500, 0, 41.5);
        DiagnosticEvents.CollectionExported(logger, "manabox-csv", DiagnosticEvents.CollectionBrowserTransport, 100, 20, 3.0);
        DiagnosticEvents.CollectionExported(logger, Hostile, Hostile, 1, 0, 1.0);
        DiagnosticEvents.CollectionExportAborted(logger, "grimoire-backup", DiagnosticEvents.CollectionBrowserTransport, "database", 1000, 12.0);
        DiagnosticEvents.CollectionExportAborted(logger, "grimoire-backup", DiagnosticEvents.CollectionPublicTransport, "write_timeout", 0, 60000.0);
        DiagnosticEvents.CollectionExportAborted(logger, "grimoire-backup", DiagnosticEvents.CollectionBrowserTransport, "client_disconnected", 2000, 9.0);
        DiagnosticEvents.CollectionExportAborted(logger, Hostile, Hostile, Hostile, 3, 2.0);

        Assert.Equal([1750, 1750, 1750, 1751, 1751, 1751, 1751], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.Equal(
            [LogLevel.Information, LogLevel.Information, LogLevel.Information, LogLevel.Warning, LogLevel.Warning, LogLevel.Warning, LogLevel.Warning],
            logs.Entries.Select(static entry => entry.Level));
        Assert.All(logs.Entries, static entry =>
        {
            foreach (var secret in ExportSecrets)
            {
                Assert.DoesNotContain(secret, entry.SearchableText, StringComparison.Ordinal);
            }
        });
        Assert.Contains(
            "route=collection_export outcome=exported format=grimoire-backup transport=api_v1 copiesWritten=2500 copiesLeftOut=0 elapsedMs=41.5",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("format=manabox-csv transport=app_api copiesWritten=100 copiesLeftOut=20", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("format=unknown transport=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains(
            "route=collection_export outcome=aborted format=grimoire-backup transport=app_api reason=database copiesWritten=1000 elapsedMs=12",
            logs.Entries[3].Message,
            StringComparison.Ordinal);
        Assert.Contains("transport=api_v1 reason=write_timeout copiesWritten=0", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("reason=client_disconnected copiesWritten=2000", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("format=unknown transport=unknown reason=unknown copiesWritten=3", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Equal("grimoire-backup", logs.Entries[0].Properties["format"]);
    }

    /// <summary>
    /// The backup import events carry the mode, the outcome, the reason, and the issue codes as
    /// tokens and every count and the elapsed time as numbers: never a name, set code, collector
    /// number, note, or id, even when a hostile value reaches a wrapper.
    /// </summary>
    [Fact]
    public void CollectionBackupEventsReduceHostileValuesToTokens()
    {
        using var logs = new TestLogCollectorProvider();
        var logger = logs.CreateLogger("Collection");
        const string Hostile = "Host=db;Password=secret Lightning Bolt STA 105 trade binder 1d3f5b79-2a4c-4e6a-8b0d-2f4a6c8e0b11";

        DiagnosticEvents.CollectionBackupPreviewed(
            logger, "merge", "same", "file", true, 5, 1, 1, 1, 1, 1, 0, ["print_not_in_catalog", "invalid_copy", "print_not_in_catalog", Hostile], [], 12.5);
        DiagnosticEvents.CollectionBackupPreviewed(logger, "replace", "unknown", "unknown", false, 0, 0, 0, 0, 0, 0, 0, [], ["malformed_json"], 1.0);
        DiagnosticEvents.CollectionBackupPreviewed(logger, Hostile, Hostile, Hostile, false, 0, 0, 0, 0, 0, 0, 0, [], [Hostile], 1.0);
        DiagnosticEvents.CollectionBackupApplied(logger, "replace", "other", "new", 1, 2, 3, 4, 5, 6, 40.0);
        DiagnosticEvents.CollectionBackupApplied(logger, Hostile, Hostile, Hostile, 0, 0, 0, 0, 0, 0, 2.0);
        DiagnosticEvents.CollectionBackupRefused(logger, "merge", "stale", "preview_fingerprint");
        DiagnosticEvents.CollectionBackupRefused(logger, "replace", "stale", "catalog_reference");
        DiagnosticEvents.CollectionBackupRefused(logger, "replace", "incomplete", "incomplete");
        DiagnosticEvents.CollectionBackupRefused(logger, Hostile, Hostile, Hostile);

        Assert.Equal([1752, 1752, 1752, 1753, 1753, 1754, 1754, 1754, 1754], logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.All(logs.Entries, static entry =>
        {
            Assert.Equal(LogLevel.Information, entry.Level);
            foreach (var secret in ExportSecrets)
            {
                Assert.DoesNotContain(secret, entry.SearchableText, StringComparison.Ordinal);
            }
        });
        Assert.Contains(
            "route=collection_import outcome=complete mode=merge account=same ids=file copiesRead=5 copiesToCreate=1 copiesToUpdate=1 copiesUnchanged=1 " +
            "copiesKeptNewer=1 copiesSkipped=1 copiesToDelete=0 issueCodes=invalid_copy:1,print_not_in_catalog:2,unknown:1 fileCodes= elapsedMs=12.5",
            logs.Entries[0].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=incomplete mode=replace account=unknown ids=unknown copiesRead=0", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("issueCodes= fileCodes=malformed_json:1", logs.Entries[1].Message, StringComparison.Ordinal);
        Assert.Contains("mode=unknown account=unknown ids=unknown", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains("fileCodes=unknown:1", logs.Entries[2].Message, StringComparison.Ordinal);
        Assert.Contains(
            "route=collection_import outcome=applied mode=replace account=other ids=new copiesCreated=1 copiesUpdated=2 copiesDeleted=3 copiesUnchanged=4 " +
            "copiesKeptNewer=5 copiesSkipped=6 elapsedMs=40",
            logs.Entries[3].Message,
            StringComparison.Ordinal);
        Assert.Contains("outcome=applied mode=unknown account=unknown ids=unknown copiesCreated=0", logs.Entries[4].Message, StringComparison.Ordinal);
        Assert.Contains("route=collection_import outcome=stale mode=merge reason=preview_fingerprint", logs.Entries[5].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=stale mode=replace reason=catalog_reference", logs.Entries[6].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=incomplete mode=replace reason=incomplete", logs.Entries[7].Message, StringComparison.Ordinal);
        Assert.Contains("outcome=unknown mode=unknown reason=unknown", logs.Entries[8].Message, StringComparison.Ordinal);
        Assert.Equal("merge", logs.Entries[0].Properties["mode"]);
        Assert.Equal("same", logs.Entries[0].Properties["account"]);
        Assert.Equal("other", logs.Entries[3].Properties["account"]);
        Assert.Equal("file", logs.Entries[0].Properties["ids"]);
        Assert.Equal("new", logs.Entries[3].Properties["ids"]);
    }

    /// <summary>
    /// The backup provider logs <c>1752</c> with the file's account match: <c>same</c> for the
    /// owner's marker, <c>none</c> for no marker, <c>other</c> for another, and <c>unknown</c>
    /// for an invalid marker or a <c>newer_version</c> file; <c>1753</c> with the match it
    /// applied. Each carries <c>ids</c>: <c>file</c> for a <c>same</c> file and a <c>none</c> file
    /// with <c>use</c>, <c>new</c> for an <c>other</c> file and a <c>none</c> file with
    /// <c>new</c>, and <c>unknown</c> when the match is. No captured event holds a marker or a
    /// copy id.
    /// </summary>
    [Fact]
    public void TheBackupProviderLogsTheAccountMatchAndNeverAMarkerOrAnId()
    {
        using var logs = new TestLogCollectorProvider();
        using var factory = LoggerFactory.Create(builder => builder.AddProvider(logs));
        var provider = new GrimoireBackupImportProvider(null!, factory.CreateLogger<GrimoireBackupImportProvider>());
        var owner = Guid.Parse("00000000-0000-4000-8000-0000000000a1");
        var ownMarker = CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(owner));
        var otherMarker = CollectionBackupFormat.IdText(CollectionBackupAccount.Marker(Guid.Parse("00000000-0000-4000-8000-0000000000b2")));
        const string CopyId = "0c0c0001-0000-4000-8000-000000000001";
        (string Account, string Version, CollectionBackupNoAccountIds NoAccountIds)[] files =
        [
            ($"\"{ownMarker}\"", "1", CollectionBackupNoAccountIds.Use),
            ($"\"{ownMarker}\"", "1", CollectionBackupNoAccountIds.New),
            ("null", "1", CollectionBackupNoAccountIds.Use),
            ("null", "1", CollectionBackupNoAccountIds.New),
            ($"\"{otherMarker}\"", "1", CollectionBackupNoAccountIds.Use),
            ("\"34c20e5a\"", "1", CollectionBackupNoAccountIds.New),
            ($"\"{ownMarker}\"", "2", CollectionBackupNoAccountIds.Use)
        ];

        foreach (var (account, version, noAccountIds) in files)
        {
            var file = Encoding.UTF8.GetBytes(
                $$"""{"format":"grimoire-collection-backup","version":{{version}},"exported_at":"2026-12-01T09:30:00Z","source":"web","account":{{account}},"copies":[""" +
                $$"""{"id":"{{CopyId}}","game":"other","name":"Test Card","finish":"nonfoil","condition":"near_mint","inserted_at":"2026-06-01T10:00:00Z","updated_at":"2026-06-01T10:00:00Z"}]}""");
            var plan = CollectionBackupPlanner.Plan(
                CollectionBackupReader.Read(file), CollectionBackupMode.Merge, noAccountIds, true, new Dictionary<Guid, CatalogPrintReference>(), [], owner,
                new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));
            var imported = new GrimoireBackupImportPlan(plan, "f", "s", []);
            provider.LogPreviewed(imported, 1.0);
            if (plan.Complete)
            {
                provider.LogApplied(imported, new GrimoireBackupImportApplied(1, 0, 0, 0, 0, 0), 2.0);
            }
        }

        Assert.Equal(
            [1752, 1753, 1752, 1753, 1752, 1753, 1752, 1753, 1752, 1753, 1752, 1752],
            logs.Entries.Select(static entry => entry.EventId.Id));
        Assert.Equal(
            ["same", "same", "same", "same", "none", "none", "none", "none", "other", "other", "unknown", "unknown"],
            logs.Entries.Select(static entry => (string?)entry.Properties["account"]));
        Assert.Equal(
            ["file", "file", "file", "file", "file", "file", "new", "new", "new", "new", "unknown", "unknown"],
            logs.Entries.Select(static entry => (string?)entry.Properties["ids"]));
        Assert.All(logs.Entries, entry =>
        {
            Assert.DoesNotContain(ownMarker, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(otherMarker, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(CopyId, entry.SearchableText, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(owner.ToString(), entry.SearchableText, StringComparison.OrdinalIgnoreCase);
        });
    }
}
