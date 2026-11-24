using System.Diagnostics;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The decks event block, <c>1800</c>–<c>1899</c>:
/// <list type="bullet">
/// <item><c>1800</c>–<c>1819</c>, the shape step and feature availability: shape created,
/// verified, refused by object class, ownership refused, and the deck feature unavailable.</item>
/// <item><c>1820</c>–<c>1849</c>, construction: deck created, updated, and deleted, entry
/// and commander changes, and the deadlock retry.</item>
/// <item><c>1850</c>–<c>1879</c>, import: previewed, applied, rejected as stale, and
/// rejected as incomplete.</item>
/// <item><c>1880</c>–<c>1899</c>, unused: no event may use them.</item>
/// </list>
/// Every event carries the trace identifier, a fixed outcome, and the elapsed time. Every
/// other value is a count, a flag, or a token from a closed set that the wrappers enforce:
/// never import source text, a file name or its contents, a card, deck, or note text, an
/// Oracle card, print, deck, or owner identifier, or a fingerprint.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The first event id of the decks block.</summary>
    internal const int DecksFirstEventId = 1800;

    /// <summary>The last event id of the decks block.</summary>
    internal const int DecksLastEventId = 1899;

    internal const int DecksPersistenceFirstEventId = 1800;
    internal const int DecksPersistenceLastEventId = 1819;
    internal const int DecksConstructionFirstEventId = 1820;
    internal const int DecksConstructionLastEventId = 1849;
    internal const int DecksImportFirstEventId = 1850;
    internal const int DecksImportLastEventId = 1879;

    /// <summary>The transport token of <c>/app-api/decks/**</c>.</summary>
    public const string DecksBrowserTransport = "app_api";

    /// <summary>The transport token of a published in-process Decks contract.</summary>
    public const string DecksContractTransport = "contract";

    private const string DecksTraceIdFallback = "decks";

    private static readonly string[] DeckImportModes = ["merge_add", "replace_touched_sections", "replace_all"];
    private static readonly string[] DeckImportSources = ["text", "file", "create"];
    private static readonly string[] DeckImportOperations = ["apply", "create"];
    private static readonly string[] DeckImportStaleReasons =
        ["deck_fingerprint", "preview_fingerprint", "catalog_reference", "deadlock"];
    private static readonly string[] DeckEntryChanges = ["added", "updated", "removed"];
    private static readonly string[] DeckEntrySections = ["mainboard", "sideboard", "maybeboard"];
    private static readonly string[] DeckCommanderChanges = ["designated", "removed"];
    private static readonly string[] DeckMutationKinds =
        ["create", "update", "delete", "entry", "commander", "import_apply", "create_with_import"];
    private static readonly string[] DeckRetryOutcomes = ["committed", "stale", "conflict"];
    private static readonly string[] DecksUnavailableStates = ["absent", "incompatible"];

    private static string DecksTraceId => Activity.Current?.Id ?? DecksTraceIdFallback;

    public static void DeckShapeCreated(ILogger logger, string manifestVersion, double elapsedMs)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogDeckShapeCreated(logger, LifecycleTraceId, "migrate", "created", safeVersion, elapsedMs);
    }

    public static void DeckShapeVerified(ILogger logger, string manifestVersion, double elapsedMs)
    {
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogDeckShapeVerified(logger, LifecycleTraceId, "migrate", "verified", safeVersion, elapsedMs);
    }

    /// <summary>A partial table set or a mismatch, by object class and the expected manifest version.</summary>
    public static void DeckShapeRefused(
        ILogger logger,
        string reason,
        string objectClass,
        string manifestVersion,
        double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeObjectClass = SafeToken(objectClass, "unknown");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogDeckShapeRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            safeObjectClass,
            safeVersion,
            elapsedMs);
    }

    /// <summary>The preflight found a table or a referenced table the migration role may not use.</summary>
    public static void DeckShapeOwnershipRefused(ILogger logger, string reason, string manifestVersion, double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeVersion = SafeToken(manifestVersion, "unknown");
        LogDeckShapeOwnershipRefused(logger, LifecycleTraceId, "migrate", "refused", safeReason, safeVersion, elapsedMs);
    }

    /// <summary>
    /// A deck operation or published contract refused because the deck feature is
    /// unavailable, by state (<c>absent</c> or <c>incompatible</c>) and object class.
    /// </summary>
    public static void DecksUnavailable(
        ILogger logger,
        string transport,
        string state,
        string objectClass,
        double elapsedMs)
    {
        var safeTransport = SafeDecksTransport(transport);
        var safeState = OneOf(state, DecksUnavailableStates);
        var safeObjectClass = SafeToken(objectClass, "unknown");
        LogDecksUnavailable(logger, DecksTraceId, "decks", "unavailable", safeTransport, safeState, safeObjectClass, elapsedMs);
    }

    public static void DeckCreated(ILogger logger, bool withImport, double elapsedMs)
    {
        LogDeckCreated(logger, DecksTraceId, "decks", "created", withImport, elapsedMs);
    }

    /// <summary>A metadata update: name, format, or notes.</summary>
    public static void DeckUpdated(ILogger logger, double elapsedMs)
    {
        LogDeckUpdated(logger, DecksTraceId, "decks", "updated", elapsedMs);
    }

    public static void DeckDeleted(ILogger logger, double elapsedMs)
    {
        LogDeckDeleted(logger, DecksTraceId, "decks", "deleted", elapsedMs);
    }

    /// <summary>An entry added, its quantity updated, or the entry removed.</summary>
    public static void DeckEntryChanged(ILogger logger, string change, string section, double elapsedMs)
    {
        var safeChange = OneOf(change, DeckEntryChanges);
        var safeSection = OneOf(section, DeckEntrySections);
        LogDeckEntryChanged(logger, DecksTraceId, "decks", "committed", safeChange, safeSection, elapsedMs);
    }

    /// <summary>A commander designated or its designation removed.</summary>
    public static void DeckCommanderChanged(ILogger logger, string change, int commanderCount, double elapsedMs)
    {
        var safeChange = OneOf(change, DeckCommanderChanges);
        LogDeckCommanderChanged(logger, DecksTraceId, "decks", "committed", safeChange, commanderCount, elapsedMs);
    }

    /// <summary>
    /// A construction mutation hit a deadlock and was retried once, with the retry's
    /// outcome: <c>committed</c>, or <c>stale</c> or <c>conflict</c> after a second deadlock.
    /// </summary>
    public static void DeckConstructionDeadlockRetried(ILogger logger, string kind, string outcome, double elapsedMs)
    {
        var safeKind = OneOf(kind, DeckMutationKinds);
        var safeOutcome = OneOf(outcome, DeckRetryOutcomes);
        LogDeckConstructionDeadlockRetried(logger, DecksTraceId, "decks", safeOutcome, safeKind, elapsedMs);
    }

    /// <summary>A preview built, by mode, source, completeness, row count, and issue counts by severity.</summary>
    public static void DeckImportPreviewed(
        ILogger logger,
        string mode,
        string source,
        bool complete,
        int rowCount,
        int errorCount,
        int warningCount,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeMode = OneOf(mode, DeckImportModes);
        var safeSource = OneOf(source, DeckImportSources);
        LogDeckImportPreviewed(
            logger,
            DecksTraceId,
            "deck_import",
            complete ? "complete" : "incomplete",
            safeMode,
            safeSource,
            rowCount,
            errorCount,
            warningCount,
            elapsedMs);
    }

    /// <summary>An apply or create-with-import committed, by mode and mutation summary counts.</summary>
    public static void DeckImportApplied(
        ILogger logger,
        string operation,
        string mode,
        int inserted,
        int updated,
        int deleted,
        double elapsedMs)
    {
        var safeOperation = OneOf(operation, DeckImportOperations);
        var safeMode = OneOf(mode, DeckImportModes);
        LogDeckImportApplied(
            logger,
            DecksTraceId,
            "deck_import",
            "applied",
            safeOperation,
            safeMode,
            inserted,
            updated,
            deleted,
            elapsedMs);
    }

    /// <summary>
    /// An apply rejected as stale, by which check failed: the deck fingerprint, the preview
    /// fingerprint, a catalog row gone since resolution, or a second deadlock.
    /// </summary>
    public static void DeckImportStale(ILogger logger, string operation, string mode, string reason, double elapsedMs)
    {
        var safeOperation = OneOf(operation, DeckImportOperations);
        var safeMode = OneOf(mode, DeckImportModes);
        var safeReason = OneOf(reason, DeckImportStaleReasons);
        LogDeckImportStale(logger, DecksTraceId, "deck_import", "stale", safeOperation, safeMode, safeReason, elapsedMs);
    }

    /// <summary>An apply or create-with-import rejected because the rebuilt preview is incomplete.</summary>
    public static void DeckImportIncomplete(
        ILogger logger,
        string operation,
        string mode,
        int errorCount,
        double elapsedMs)
    {
        var safeOperation = OneOf(operation, DeckImportOperations);
        var safeMode = OneOf(mode, DeckImportModes);
        LogDeckImportIncomplete(logger, DecksTraceId, "deck_import", "incomplete", safeOperation, safeMode, errorCount, elapsedMs);
    }

    private static string SafeDecksTransport(string transport) =>
        transport is DecksBrowserTransport or DecksContractTransport ? transport : "unknown";

    private static string OneOf(string value, string[] allowed) =>
        Array.IndexOf(allowed, value) >= 0 ? value : "unknown";

    [LoggerMessage(EventId = 1800, EventName = "DeckShapeCreated", Level = LogLevel.Information,
        Message = "Deck shape created traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogDeckShapeCreated(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 1801, EventName = "DeckShapeVerified", Level = LogLevel.Information,
        Message = "Deck shape verified traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogDeckShapeVerified(
        ILogger logger, string traceId, string route, string outcome, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 1802, EventName = "DeckShapeRefused", Level = LogLevel.Error,
        Message = "Deck shape refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogDeckShapeRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string objectClass,
        string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 1803, EventName = "DeckShapeOwnershipRefused", Level = LogLevel.Error,
        Message = "Deck shape ownership refused traceId={traceId} route={route} outcome={outcome} reason={reason} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogDeckShapeOwnershipRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 1804, EventName = "DecksUnavailable", Level = LogLevel.Warning,
        Message = "Decks unavailable traceId={traceId} route={route} outcome={outcome} transport={transport} state={state} objectClass={objectClass} elapsedMs={elapsedMs}")]
    private static partial void LogDecksUnavailable(
        ILogger logger, string traceId, string route, string outcome, string transport, string state, string objectClass,
        double elapsedMs);

    [LoggerMessage(EventId = 1820, EventName = "DeckCreated", Level = LogLevel.Information,
        Message = "Deck created traceId={traceId} route={route} outcome={outcome} withImport={withImport} elapsedMs={elapsedMs}")]
    private static partial void LogDeckCreated(
        ILogger logger, string traceId, string route, string outcome, bool withImport, double elapsedMs);

    [LoggerMessage(EventId = 1821, EventName = "DeckUpdated", Level = LogLevel.Information,
        Message = "Deck updated traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogDeckUpdated(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);

    [LoggerMessage(EventId = 1822, EventName = "DeckDeleted", Level = LogLevel.Information,
        Message = "Deck deleted traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogDeckDeleted(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);

    [LoggerMessage(EventId = 1823, EventName = "DeckEntryChanged", Level = LogLevel.Information,
        Message = "Deck entry changed traceId={traceId} route={route} outcome={outcome} change={change} section={section} elapsedMs={elapsedMs}")]
    private static partial void LogDeckEntryChanged(
        ILogger logger, string traceId, string route, string outcome, string change, string section, double elapsedMs);

    [LoggerMessage(EventId = 1824, EventName = "DeckCommanderChanged", Level = LogLevel.Information,
        Message = "Deck commander changed traceId={traceId} route={route} outcome={outcome} change={change} commanderCount={commanderCount} elapsedMs={elapsedMs}")]
    private static partial void LogDeckCommanderChanged(
        ILogger logger, string traceId, string route, string outcome, string change, int commanderCount, double elapsedMs);

    [LoggerMessage(EventId = 1825, EventName = "DeckConstructionDeadlockRetried", Level = LogLevel.Warning,
        Message = "Deck construction deadlock retried traceId={traceId} route={route} outcome={outcome} kind={kind} elapsedMs={elapsedMs}")]
    private static partial void LogDeckConstructionDeadlockRetried(
        ILogger logger, string traceId, string route, string outcome, string kind, double elapsedMs);

    [LoggerMessage(EventId = 1850, EventName = "DeckImportPreviewed", Level = LogLevel.Information,
        Message = "Deck import previewed traceId={traceId} route={route} outcome={outcome} mode={mode} source={source} rowCount={rowCount} errorCount={errorCount} warningCount={warningCount} elapsedMs={elapsedMs}")]
    private static partial void LogDeckImportPreviewed(
        ILogger logger, string traceId, string route, string outcome, string mode, string source, int rowCount,
        int errorCount, int warningCount, double elapsedMs);

    [LoggerMessage(EventId = 1851, EventName = "DeckImportApplied", Level = LogLevel.Information,
        Message = "Deck import applied traceId={traceId} route={route} outcome={outcome} operation={operation} mode={mode} inserted={inserted} updated={updated} deleted={deleted} elapsedMs={elapsedMs}")]
    private static partial void LogDeckImportApplied(
        ILogger logger, string traceId, string route, string outcome, string operation, string mode, int inserted,
        int updated, int deleted, double elapsedMs);

    [LoggerMessage(EventId = 1852, EventName = "DeckImportStale", Level = LogLevel.Information,
        Message = "Deck import rejected traceId={traceId} route={route} outcome={outcome} operation={operation} mode={mode} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogDeckImportStale(
        ILogger logger, string traceId, string route, string outcome, string operation, string mode, string reason,
        double elapsedMs);

    [LoggerMessage(EventId = 1853, EventName = "DeckImportIncomplete", Level = LogLevel.Information,
        Message = "Deck import rejected traceId={traceId} route={route} outcome={outcome} operation={operation} mode={mode} errorCount={errorCount} elapsedMs={elapsedMs}")]
    private static partial void LogDeckImportIncomplete(
        ILogger logger, string traceId, string route, string outcome, string operation, string mode, int errorCount,
        double elapsedMs);
}
