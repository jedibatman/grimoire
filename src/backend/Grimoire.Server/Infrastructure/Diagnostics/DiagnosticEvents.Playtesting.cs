using System.Diagnostics;

namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// The playtesting event block, <c>2100</c>–<c>2199</c>:
/// <list type="bullet">
/// <item><c>2100</c>–<c>2119</c>, the session store: started, ended by reason, refused at the
/// global cap, and the periodic sweep. Each carries the live session count.</item>
/// <item><c>2120</c>–<c>2149</c>, commands: applied, rejected by reason, state conflict by
/// cause, stale, a reused command identifier, a replayed command, and AI advancement with
/// its steps and stop reason.</item>
/// <item><c>2150</c>–<c>2169</c>, readiness and start: the evaluated outcome with blocker
/// counts by scope, a refused table request by reason, and an unavailable dependency.</item>
/// <item><c>2170</c>–<c>2179</c>, the rules and rules text shape steps: created, verified,
/// refused by object class, and ownership refused, for each step.</item>
/// <item><c>2180</c>–<c>2189</c>, the <c>rules-ingest</c> and <c>banlist-ingest</c>
/// commands. A completed rules ingest carries its rule, heading, and text-row counts, with
/// the outcome <c>text_added</c> when it filled in the text of a ruleset fetched by URL.</item>
/// <item><c>2190</c>–<c>2199</c>, the <c>playtest-coverage</c> command.</item>
/// </list>
/// Every event carries the trace identifier and a fixed outcome. Every other value is a
/// count, a flag, an elapsed time, a token from a closed set that the wrappers enforce, or the
/// first 12 hexadecimal characters of a session fingerprint. Events never carry a session,
/// deck, user, card, or action identifier, a deck or card name, a seed, a choice value, a
/// state hash, a read model, rules text or an example, a URL, or a file path.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The first event id of the playtesting block.</summary>
    internal const int PlaytestingFirstEventId = 2100;

    /// <summary>The last event id of the playtesting block.</summary>
    internal const int PlaytestingLastEventId = 2199;

    internal const int PlaytestStoreFirstEventId = 2100;
    internal const int PlaytestStoreLastEventId = 2119;
    internal const int PlaytestCommandFirstEventId = 2120;
    internal const int PlaytestCommandLastEventId = 2149;
    internal const int PlaytestReadinessFirstEventId = 2150;
    internal const int PlaytestReadinessLastEventId = 2169;
    internal const int PlaytestRulesShapeFirstEventId = 2170;
    internal const int PlaytestRulesShapeLastEventId = 2179;
    internal const int PlaytestIngestFirstEventId = 2180;
    internal const int PlaytestIngestLastEventId = 2189;
    internal const int PlaytestCoverageFirstEventId = 2190;
    internal const int PlaytestCoverageLastEventId = 2199;

    private const string PlaytestTraceIdFallback = "playtesting";
    private const string PlaytestNone = "none";
    private const string PlaytestUnknown = "unknown";
    private const int PlaytestFingerprintPrefixLength = 12;

    private static readonly string[] PlaytestEndReasons = ["deleted", "idle_expired", "lifetime_expired", "evicted", "stale"];
    private static readonly string[] PlaytestCommandRoutes = ["playtest_action", "playtest_advance"];
    private static readonly string[] PlaytestConflictCauses = ["state_hash", "gate_timeout"];
    private static readonly string[] PlaytestStopReasons =
        ["human_choice", "game_over", "no_legal_actions", "budget_exhausted", "ai_failed"];
    private static readonly string[] PlaytestReadinessRoutes = ["playtest_readiness", "playtest_start", "playtest_coverage"];
    private static readonly string[] PlaytestReadinessOutcomes = ["ready", "blocked"];
    private static readonly string[] PlaytestRequestRejections =
    [
        "deck_not_found", "malformed_opponent", "opponent_count", "duplicate_opponent", "human_as_opponent",
        "opponent_unavailable", "opponent_not_commander"
    ];
    private static readonly string[] PlaytestDependencies = ["decks", "catalog", "rules"];
    private static readonly string[] PlaytestDependencyRoutes =
    [
        "playtest_setup", "playtest_readiness", "playtest_start", "playtest_read", "playtest_action", "playtest_advance",
        "playtest_delete"
    ];
    private static readonly string[] PlaytestUnavailableStates = ["absent", "incompatible"];
    private const string PlaytestCapabilityVersionPrefix = "capabilities-";
    private static readonly string[] PlaytestAiPolicyVersions = ["playtester-ai-policy-v2"];
    private static readonly string[] RulesIngestSourceKinds = ["file", "url"];
    private static readonly string[] RulesIngestFailures = ["parse_failed"];
    private static readonly string[] RulesIngestRefusals =
    [
        "invalid_input", "path_refused", "insecure_url", "fetch_failed", "fetch_timeout", "response_too_large",
        "http_status", "duplicate", "unavailable"
    ];
    private static readonly string[] BanlistIngestRefusals = ["invalid_input", "path_refused", "duplicate", "unavailable"];
    private static readonly string[] PlaytestCoverageModes = ["table", "catalog"];
    private static readonly string[] PlaytestCoverageRefusals =
        ["invalid_input", "deck_not_found", "opponents_invalid", "unavailable"];

    private static string PlaytestTraceId => Activity.Current?.Id ?? PlaytestTraceIdFallback;

    /// <summary>
    /// A session was registered. <paramref name="evicted"/> is true when the owner's least
    /// recently touched session was evicted to stay within the per-user cap.
    /// </summary>
    public static void PlaytestSessionStarted(
        ILogger logger,
        int liveCount,
        int userLiveCount,
        bool evicted,
        string aiPolicyVersion,
        string capabilityVersion,
        string sessionFingerprint,
        double elapsedMs)
    {
        var safeAiPolicyVersion = OneOf(aiPolicyVersion, PlaytestAiPolicyVersions);
        var safeCapabilityVersion = SafeCapabilityVersion(capabilityVersion);
        var fingerprint = FingerprintPrefix(sessionFingerprint);
        LogPlaytestSessionStarted(
            logger,
            PlaytestTraceId,
            "playtest_start",
            "started",
            liveCount,
            userLiveCount,
            evicted,
            safeAiPolicyVersion,
            safeCapabilityVersion,
            fingerprint,
            elapsedMs);
    }

    /// <summary>
    /// A session was removed: <c>deleted</c>, <c>idle_expired</c>, <c>lifetime_expired</c>,
    /// <c>evicted</c>, or <c>stale</c>.
    /// </summary>
    public static void PlaytestSessionEnded(
        ILogger logger,
        string reason,
        int liveCount,
        double ageSeconds,
        string sessionFingerprint)
    {
        var safeReason = OneOf(reason, PlaytestEndReasons);
        var fingerprint = FingerprintPrefix(sessionFingerprint);
        LogPlaytestSessionEnded(
            logger,
            PlaytestTraceId,
            "playtest_session",
            "ended",
            safeReason,
            liveCount,
            ageSeconds,
            fingerprint);
    }

    /// <summary>A start by a user under their own cap was refused at the global cap.</summary>
    public static void PlaytestSessionCapacityRefused(ILogger logger, int liveCount, int globalCap)
    {
        LogPlaytestSessionCapacityRefused(
            logger,
            PlaytestTraceId,
            "playtest_start",
            "refused",
            liveCount,
            globalCap);
    }

    /// <summary>The periodic sweep removed <paramref name="removedCount"/> expired sessions.</summary>
    public static void PlaytestSessionSweepCompleted(ILogger logger, int removedCount, int liveCount, double elapsedMs)
    {
        LogPlaytestSessionSweepCompleted(
            logger,
            PlaytestTraceIdFallback,
            "playtest_sweep",
            "swept",
            removedCount,
            liveCount,
            elapsedMs);
    }

    /// <summary>An action or continue command was applied and published.</summary>
    public static void PlaytestCommandApplied(
        ILogger logger,
        string route,
        string stopReason,
        int aiSteps,
        string sessionFingerprint,
        double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        var safeStopReason = OneOf(stopReason, PlaytestStopReasons);
        var fingerprint = FingerprintPrefix(sessionFingerprint);
        LogPlaytestCommandApplied(
            logger,
            PlaytestTraceId,
            safeRoute,
            "applied",
            safeStopReason,
            aiSteps,
            fingerprint,
            elapsedMs);
    }

    /// <summary>
    /// A command was rejected with a <c>422</c>: an unknown action, a rejected choice, a rules
    /// error, or nothing to advance. The reason is the server's own snake_case code.
    /// </summary>
    public static void PlaytestCommandRejected(ILogger logger, string route, string reason, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        var safeReason = SafeToken(reason, PlaytestUnknown);
        LogPlaytestCommandRejected(
            logger,
            PlaytestTraceId,
            safeRoute,
            "rejected",
            safeReason,
            elapsedMs);
    }

    /// <summary>A command answered a state conflict: an expected hash mismatch or a gate timeout.</summary>
    public static void PlaytestCommandConflict(ILogger logger, string route, string cause, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        var safeCause = OneOf(cause, PlaytestConflictCauses);
        LogPlaytestCommandConflict(
            logger,
            PlaytestTraceId,
            safeRoute,
            "conflict",
            safeCause,
            elapsedMs);
    }

    /// <summary>The pre-action freshness check found changed decks; the session was removed.</summary>
    public static void PlaytestCommandStale(ILogger logger, string route, int staleDeckCount, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        LogPlaytestCommandStale(
            logger,
            PlaytestTraceId,
            safeRoute,
            "stale",
            staleDeckCount,
            elapsedMs);
    }

    /// <summary>A command identifier was reused with a different request body.</summary>
    public static void PlaytestCommandReused(ILogger logger, string route, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        LogPlaytestCommandReused(
            logger,
            PlaytestTraceId,
            safeRoute,
            "reused",
            elapsedMs);
    }

    /// <summary>An applied command was retried and answered from the ledger without applying anything.</summary>
    public static void PlaytestCommandReplayed(ILogger logger, string route, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestCommandRoutes);
        LogPlaytestCommandReplayed(
            logger,
            PlaytestTraceId,
            safeRoute,
            "replayed",
            elapsedMs);
    }

    /// <summary>
    /// The AI seats advanced: the stop reason, the steps taken, the AI policy version, and,
    /// for <c>ai_failed</c>, the rules error code (otherwise <c>none</c>).
    /// </summary>
    public static void PlaytestAiAdvanced(
        ILogger logger,
        string stopReason,
        int steps,
        string aiPolicyVersion,
        string? errorCode,
        double elapsedMs)
    {
        var safeStopReason = OneOf(stopReason, PlaytestStopReasons);
        var outcome = safeStopReason == "ai_failed" ? "failed" : "advanced";
        var safeAiPolicyVersion = OneOf(aiPolicyVersion, PlaytestAiPolicyVersions);
        var safeErrorCode = errorCode is null ? PlaytestNone : SafeToken(errorCode, PlaytestUnknown);
        LogPlaytestAiAdvanced(
            logger,
            PlaytestTraceId,
            "playtest_ai",
            outcome,
            safeStopReason,
            steps,
            safeAiPolicyVersion,
            safeErrorCode,
            elapsedMs);
    }

    /// <summary>Readiness was evaluated for a preview, a start, or a coverage run.</summary>
    public static void PlaytestReadinessEvaluated(
        ILogger logger,
        string route,
        string outcome,
        int tableBlockerCount,
        int deckBlockerCount,
        double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestReadinessRoutes);
        var safeOutcome = OneOf(outcome, PlaytestReadinessOutcomes);
        LogPlaytestReadinessEvaluated(
            logger,
            PlaytestTraceId,
            safeRoute,
            safeOutcome,
            tableBlockerCount,
            deckBlockerCount,
            elapsedMs);
    }

    /// <summary>A readiness or start request was refused before evaluation, by the check that failed.</summary>
    public static void PlaytestRequestRejected(ILogger logger, string route, string reason, double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestReadinessRoutes);
        var safeReason = OneOf(reason, PlaytestRequestRejections);
        LogPlaytestRequestRejected(
            logger,
            PlaytestTraceId,
            safeRoute,
            "rejected",
            safeReason,
            elapsedMs);
    }

    /// <summary>
    /// An operation answered unavailable because the <c>decks</c>, <c>catalog</c>, or
    /// <c>rules</c> dependency is absent or incompatible.
    /// </summary>
    public static void PlaytestDependencyUnavailable(
        ILogger logger,
        string route,
        string dependency,
        string state,
        double elapsedMs)
    {
        var safeRoute = OneOf(route, PlaytestDependencyRoutes);
        var safeDependency = OneOf(dependency, PlaytestDependencies);
        var safeState = OneOf(state, PlaytestUnavailableStates);
        LogPlaytestDependencyUnavailable(
            logger,
            PlaytestTraceId,
            safeRoute,
            "unavailable",
            safeDependency,
            safeState,
            elapsedMs);
    }

    public static void PlaytestRulesShapeCreated(ILogger logger, int manifestVersion, double elapsedMs)
    {
        LogPlaytestRulesShapeCreated(
            logger,
            LifecycleTraceId,
            "migrate",
            "created",
            manifestVersion,
            elapsedMs);
    }

    public static void PlaytestRulesShapeVerified(ILogger logger, int manifestVersion, double elapsedMs)
    {
        LogPlaytestRulesShapeVerified(
            logger,
            LifecycleTraceId,
            "migrate",
            "verified",
            manifestVersion,
            elapsedMs);
    }

    /// <summary>A partial table set or a mismatch, by object class and the expected manifest version.</summary>
    public static void PlaytestRulesShapeRefused(
        ILogger logger,
        string reason,
        string objectClass,
        int manifestVersion,
        double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeObjectClass = SafeToken(objectClass, PlaytestUnknown);
        LogPlaytestRulesShapeRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            safeObjectClass,
            manifestVersion,
            elapsedMs);
    }

    /// <summary>The preflight found a ruleset table the migration role does not own.</summary>
    public static void PlaytestRulesShapeOwnershipRefused(ILogger logger, string reason, int manifestVersion, double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        LogPlaytestRulesShapeOwnershipRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            manifestVersion,
            elapsedMs);
    }

    public static void PlaytestRulesTextShapeCreated(ILogger logger, int manifestVersion, double elapsedMs)
    {
        LogPlaytestRulesTextShapeCreated(
            logger,
            LifecycleTraceId,
            "migrate",
            "created",
            manifestVersion,
            elapsedMs);
    }

    public static void PlaytestRulesTextShapeVerified(ILogger logger, int manifestVersion, double elapsedMs)
    {
        LogPlaytestRulesTextShapeVerified(
            logger,
            LifecycleTraceId,
            "migrate",
            "verified",
            manifestVersion,
            elapsedMs);
    }

    /// <summary>A mismatch or a name collision, by object class and the expected manifest version.</summary>
    public static void PlaytestRulesTextShapeRefused(
        ILogger logger,
        string reason,
        string objectClass,
        int manifestVersion,
        double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        var safeObjectClass = SafeToken(objectClass, PlaytestUnknown);
        LogPlaytestRulesTextShapeRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            safeObjectClass,
            manifestVersion,
            elapsedMs);
    }

    /// <summary>The preflight found a rule text table the migration role does not own.</summary>
    public static void PlaytestRulesTextShapeOwnershipRefused(ILogger logger, string reason, int manifestVersion, double elapsedMs)
    {
        var safeReason = SafeToken(reason, "database_refused");
        LogPlaytestRulesTextShapeOwnershipRefused(
            logger,
            LifecycleTraceId,
            "migrate",
            "refused",
            safeReason,
            manifestVersion,
            elapsedMs);
    }

    /// <summary>
    /// <c>rules-ingest</c> exited <c>0</c>: it stored a completed ruleset (outcome
    /// <c>completed</c>), or added the text rows of a completed ruleset that had none (outcome
    /// <c>text_added</c>). The counts are the ruleset's rules and headings and the text rows
    /// this run stored.
    /// </summary>
    public static void RulesIngestCompleted(
        ILogger logger,
        string sourceKind,
        int ruleCount,
        int headingCount,
        int textRowCount,
        bool textAdded,
        double elapsedMs)
    {
        var safeSourceKind = OneOf(sourceKind, RulesIngestSourceKinds);
        LogRulesIngestCompleted(
            logger,
            PlaytestTraceId,
            "rules_ingest",
            textAdded ? "text_added" : "completed",
            safeSourceKind,
            ruleCount,
            headingCount,
            textRowCount,
            elapsedMs);
    }

    /// <summary><c>rules-ingest</c> stored failed provenance (exit <c>1</c>).</summary>
    public static void RulesIngestFailed(ILogger logger, string sourceKind, string reason, double elapsedMs)
    {
        var safeSourceKind = OneOf(sourceKind, RulesIngestSourceKinds);
        var safeReason = OneOf(reason, RulesIngestFailures);
        LogRulesIngestFailed(
            logger,
            PlaytestTraceId,
            "rules_ingest",
            "failed",
            safeSourceKind,
            safeReason,
            elapsedMs);
    }

    /// <summary><c>rules-ingest</c> stored nothing: invalid input, a refused path or URL, a failed fetch, a duplicate, or unavailable.</summary>
    public static void RulesIngestRefused(ILogger logger, string sourceKind, string reason, double elapsedMs)
    {
        var safeSourceKind = OneOf(sourceKind, RulesIngestSourceKinds);
        var safeReason = OneOf(reason, RulesIngestRefusals);
        LogRulesIngestRefused(
            logger,
            PlaytestTraceId,
            "rules_ingest",
            "refused",
            safeSourceKind,
            safeReason,
            elapsedMs);
    }

    /// <summary><c>banlist-ingest</c> stored a snapshot with its entry counts by resolution.</summary>
    public static void BanlistIngestCompleted(
        ILogger logger,
        int entryCount,
        int unresolvedCount,
        int ambiguousCount,
        int categoryCount,
        double elapsedMs)
    {
        LogBanlistIngestCompleted(
            logger,
            PlaytestTraceId,
            "banlist_ingest",
            "completed",
            entryCount,
            unresolvedCount,
            ambiguousCount,
            categoryCount,
            elapsedMs);
    }

    /// <summary><c>banlist-ingest</c> stored nothing: invalid input, a refused path, a duplicate, or unavailable.</summary>
    public static void BanlistIngestRefused(ILogger logger, string reason, double elapsedMs)
    {
        var safeReason = OneOf(reason, BanlistIngestRefusals);
        LogBanlistIngestRefused(
            logger,
            PlaytestTraceId,
            "banlist_ingest",
            "refused",
            safeReason,
            elapsedMs);
    }

    /// <summary><c>playtest-coverage</c> produced its report.</summary>
    public static void PlaytestCoverageCompleted(
        ILogger logger,
        string mode,
        int cardCount,
        int unsupportedCount,
        int groupCount,
        double elapsedMs)
    {
        var safeMode = OneOf(mode, PlaytestCoverageModes);
        LogPlaytestCoverageCompleted(
            logger,
            PlaytestTraceId,
            "playtest_coverage",
            "completed",
            safeMode,
            cardCount,
            unsupportedCount,
            groupCount,
            elapsedMs);
    }

    /// <summary><c>playtest-coverage</c> produced no report.</summary>
    public static void PlaytestCoverageRefused(ILogger logger, string mode, string reason, double elapsedMs)
    {
        var safeMode = OneOf(mode, PlaytestCoverageModes);
        var safeReason = OneOf(reason, PlaytestCoverageRefusals);
        LogPlaytestCoverageRefused(
            logger,
            PlaytestTraceId,
            "playtest_coverage",
            "refused",
            safeMode,
            safeReason,
            elapsedMs);
    }

    /// <summary>
    /// A capability bundle version: <c>capabilities-</c> followed by 64 lowercase hexadecimal
    /// digits. Anything else is <c>unknown</c>.
    /// </summary>
    private static string SafeCapabilityVersion(string capabilityVersion) =>
        capabilityVersion.StartsWith(PlaytestCapabilityVersionPrefix, StringComparison.Ordinal) &&
        capabilityVersion.Length == PlaytestCapabilityVersionPrefix.Length + 64 &&
        capabilityVersion[PlaytestCapabilityVersionPrefix.Length..].All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? capabilityVersion
            : PlaytestUnknown;

    // The first 12 characters of a lowercase hexadecimal fingerprint; anything else is not a
    // fingerprint and is dropped.
    private static string FingerprintPrefix(string fingerprint) =>
        fingerprint.Length >= PlaytestFingerprintPrefixLength &&
        fingerprint.All(static character => character is >= '0' and <= '9' or >= 'a' and <= 'f')
            ? fingerprint[..PlaytestFingerprintPrefixLength]
            : PlaytestUnknown;

    [LoggerMessage(EventId = 2100, EventName = "PlaytestSessionStarted", Level = LogLevel.Information,
        Message = "Playtest session started traceId={traceId} route={route} outcome={outcome} liveCount={liveCount} userLiveCount={userLiveCount} evicted={evicted} aiPolicyVersion={aiPolicyVersion} capabilityVersion={capabilityVersion} fingerprint={fingerprint} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestSessionStarted(
        ILogger logger, string traceId, string route, string outcome, int liveCount, int userLiveCount, bool evicted,
        string aiPolicyVersion, string capabilityVersion, string fingerprint, double elapsedMs);

    [LoggerMessage(EventId = 2101, EventName = "PlaytestSessionEnded", Level = LogLevel.Information,
        Message = "Playtest session ended traceId={traceId} route={route} outcome={outcome} reason={reason} liveCount={liveCount} ageSeconds={ageSeconds} fingerprint={fingerprint}")]
    private static partial void LogPlaytestSessionEnded(
        ILogger logger, string traceId, string route, string outcome, string reason, int liveCount, double ageSeconds,
        string fingerprint);

    [LoggerMessage(EventId = 2102, EventName = "PlaytestSessionCapacityRefused", Level = LogLevel.Warning,
        Message = "Playtest session capacity refused traceId={traceId} route={route} outcome={outcome} liveCount={liveCount} globalCap={globalCap}")]
    private static partial void LogPlaytestSessionCapacityRefused(
        ILogger logger, string traceId, string route, string outcome, int liveCount, int globalCap);

    [LoggerMessage(EventId = 2103, EventName = "PlaytestSessionSweepCompleted", Level = LogLevel.Debug,
        Message = "Playtest session sweep traceId={traceId} route={route} outcome={outcome} removedCount={removedCount} liveCount={liveCount} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestSessionSweepCompleted(
        ILogger logger, string traceId, string route, string outcome, int removedCount, int liveCount, double elapsedMs);

    [LoggerMessage(EventId = 2120, EventName = "PlaytestCommandApplied", Level = LogLevel.Information,
        Message = "Playtest command applied traceId={traceId} route={route} outcome={outcome} stopReason={stopReason} aiSteps={aiSteps} fingerprint={fingerprint} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandApplied(
        ILogger logger, string traceId, string route, string outcome, string stopReason, int aiSteps, string fingerprint,
        double elapsedMs);

    [LoggerMessage(EventId = 2121, EventName = "PlaytestCommandRejected", Level = LogLevel.Information,
        Message = "Playtest command rejected traceId={traceId} route={route} outcome={outcome} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandRejected(
        ILogger logger, string traceId, string route, string outcome, string reason, double elapsedMs);

    [LoggerMessage(EventId = 2122, EventName = "PlaytestCommandConflict", Level = LogLevel.Information,
        Message = "Playtest command conflict traceId={traceId} route={route} outcome={outcome} cause={cause} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandConflict(
        ILogger logger, string traceId, string route, string outcome, string cause, double elapsedMs);

    [LoggerMessage(EventId = 2123, EventName = "PlaytestCommandStale", Level = LogLevel.Information,
        Message = "Playtest command stale traceId={traceId} route={route} outcome={outcome} staleDeckCount={staleDeckCount} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandStale(
        ILogger logger, string traceId, string route, string outcome, int staleDeckCount, double elapsedMs);

    [LoggerMessage(EventId = 2124, EventName = "PlaytestCommandReused", Level = LogLevel.Warning,
        Message = "Playtest command identifier reused traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandReused(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);

    [LoggerMessage(EventId = 2125, EventName = "PlaytestCommandReplayed", Level = LogLevel.Information,
        Message = "Playtest command replayed traceId={traceId} route={route} outcome={outcome} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCommandReplayed(
        ILogger logger, string traceId, string route, string outcome, double elapsedMs);

    [LoggerMessage(EventId = 2126, EventName = "PlaytestAiAdvanced", Level = LogLevel.Information,
        Message = "Playtest AI advanced traceId={traceId} route={route} outcome={outcome} stopReason={stopReason} steps={steps} aiPolicyVersion={aiPolicyVersion} errorCode={errorCode} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestAiAdvanced(
        ILogger logger, string traceId, string route, string outcome, string stopReason, int steps, string aiPolicyVersion,
        string errorCode, double elapsedMs);

    [LoggerMessage(EventId = 2150, EventName = "PlaytestReadinessEvaluated", Level = LogLevel.Information,
        Message = "Playtest readiness evaluated traceId={traceId} route={route} outcome={outcome} tableBlockerCount={tableBlockerCount} deckBlockerCount={deckBlockerCount} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestReadinessEvaluated(
        ILogger logger, string traceId, string route, string outcome, int tableBlockerCount, int deckBlockerCount,
        double elapsedMs);

    [LoggerMessage(EventId = 2151, EventName = "PlaytestRequestRejected", Level = LogLevel.Information,
        Message = "Playtest request rejected traceId={traceId} route={route} outcome={outcome} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRequestRejected(
        ILogger logger, string traceId, string route, string outcome, string reason, double elapsedMs);

    [LoggerMessage(EventId = 2152, EventName = "PlaytestDependencyUnavailable", Level = LogLevel.Warning,
        Message = "Playtest dependency unavailable traceId={traceId} route={route} outcome={outcome} dependency={dependency} state={state} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestDependencyUnavailable(
        ILogger logger, string traceId, string route, string outcome, string dependency, string state, double elapsedMs);

    [LoggerMessage(EventId = 2170, EventName = "PlaytestRulesShapeCreated", Level = LogLevel.Information,
        Message = "Playtest rules shape created traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesShapeCreated(
        ILogger logger, string traceId, string route, string outcome, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2171, EventName = "PlaytestRulesShapeVerified", Level = LogLevel.Information,
        Message = "Playtest rules shape verified traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesShapeVerified(
        ILogger logger, string traceId, string route, string outcome, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2172, EventName = "PlaytestRulesShapeRefused", Level = LogLevel.Error,
        Message = "Playtest rules shape refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesShapeRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string objectClass, int manifestVersion,
        double elapsedMs);

    [LoggerMessage(EventId = 2173, EventName = "PlaytestRulesShapeOwnershipRefused", Level = LogLevel.Error,
        Message = "Playtest rules shape ownership refused traceId={traceId} route={route} outcome={outcome} reason={reason} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesShapeOwnershipRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2174, EventName = "PlaytestRulesTextShapeCreated", Level = LogLevel.Information,
        Message = "Playtest rules text shape created traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesTextShapeCreated(
        ILogger logger, string traceId, string route, string outcome, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2175, EventName = "PlaytestRulesTextShapeVerified", Level = LogLevel.Information,
        Message = "Playtest rules text shape verified traceId={traceId} route={route} outcome={outcome} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesTextShapeVerified(
        ILogger logger, string traceId, string route, string outcome, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2176, EventName = "PlaytestRulesTextShapeRefused", Level = LogLevel.Error,
        Message = "Playtest rules text shape refused traceId={traceId} route={route} outcome={outcome} reason={reason} objectClass={objectClass} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesTextShapeRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, string objectClass, int manifestVersion,
        double elapsedMs);

    [LoggerMessage(EventId = 2177, EventName = "PlaytestRulesTextShapeOwnershipRefused", Level = LogLevel.Error,
        Message = "Playtest rules text shape ownership refused traceId={traceId} route={route} outcome={outcome} reason={reason} manifestVersion={manifestVersion} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestRulesTextShapeOwnershipRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, int manifestVersion, double elapsedMs);

    [LoggerMessage(EventId = 2180, EventName = "RulesIngestCompleted", Level = LogLevel.Information,
        Message = "Rules ingest completed traceId={traceId} route={route} outcome={outcome} sourceKind={sourceKind} ruleCount={ruleCount} headingCount={headingCount} textRowCount={textRowCount} elapsedMs={elapsedMs}")]
    private static partial void LogRulesIngestCompleted(
        ILogger logger, string traceId, string route, string outcome, string sourceKind, int ruleCount, int headingCount,
        int textRowCount, double elapsedMs);

    [LoggerMessage(EventId = 2181, EventName = "RulesIngestFailed", Level = LogLevel.Warning,
        Message = "Rules ingest failed traceId={traceId} route={route} outcome={outcome} sourceKind={sourceKind} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogRulesIngestFailed(
        ILogger logger, string traceId, string route, string outcome, string sourceKind, string reason, double elapsedMs);

    [LoggerMessage(EventId = 2182, EventName = "RulesIngestRefused", Level = LogLevel.Warning,
        Message = "Rules ingest refused traceId={traceId} route={route} outcome={outcome} sourceKind={sourceKind} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogRulesIngestRefused(
        ILogger logger, string traceId, string route, string outcome, string sourceKind, string reason, double elapsedMs);

    [LoggerMessage(EventId = 2183, EventName = "BanlistIngestCompleted", Level = LogLevel.Information,
        Message = "Banlist ingest completed traceId={traceId} route={route} outcome={outcome} entryCount={entryCount} unresolvedCount={unresolvedCount} ambiguousCount={ambiguousCount} categoryCount={categoryCount} elapsedMs={elapsedMs}")]
    private static partial void LogBanlistIngestCompleted(
        ILogger logger, string traceId, string route, string outcome, int entryCount, int unresolvedCount, int ambiguousCount,
        int categoryCount, double elapsedMs);

    [LoggerMessage(EventId = 2184, EventName = "BanlistIngestRefused", Level = LogLevel.Warning,
        Message = "Banlist ingest refused traceId={traceId} route={route} outcome={outcome} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogBanlistIngestRefused(
        ILogger logger, string traceId, string route, string outcome, string reason, double elapsedMs);

    [LoggerMessage(EventId = 2190, EventName = "PlaytestCoverageCompleted", Level = LogLevel.Information,
        Message = "Playtest coverage completed traceId={traceId} route={route} outcome={outcome} mode={mode} cardCount={cardCount} unsupportedCount={unsupportedCount} groupCount={groupCount} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCoverageCompleted(
        ILogger logger, string traceId, string route, string outcome, string mode, int cardCount, int unsupportedCount,
        int groupCount, double elapsedMs);

    [LoggerMessage(EventId = 2191, EventName = "PlaytestCoverageRefused", Level = LogLevel.Warning,
        Message = "Playtest coverage refused traceId={traceId} route={route} outcome={outcome} mode={mode} reason={reason} elapsedMs={elapsedMs}")]
    private static partial void LogPlaytestCoverageRefused(
        ILogger logger, string traceId, string route, string outcome, string mode, string reason, double elapsedMs);
}
