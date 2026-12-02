namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog rules support snapshot events, in the <c>1510</c>–<c>1519</c> sub-block of the catalog
/// operations block: a snapshot build that completed and one that failed. They carry the
/// completed import's identifier the build read, counts, the backoff, fixed tokens, and elapsed
/// time: never a card name, card identifier, filter value, or Oracle text.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The outcome token of a failed build that answers as catalog-unavailable.</summary>
    public const string RulesSupportSnapshotCatalogUnavailable = "catalog_unavailable";

    /// <summary>The outcome token of a failed build that answers as rules-support-unavailable.</summary>
    public const string RulesSupportSnapshotFailedOutcome = "snapshot_failed";

    private const string CatalogRulesSupportTraceId = "catalog";
    private const string CatalogRulesSupportRoute = "catalog_rules_support_snapshot";

    private static readonly string[] RulesSupportSnapshotFailureOutcomes =
        [RulesSupportSnapshotCatalogUnavailable, RulesSupportSnapshotFailedOutcome];

    /// <summary>A snapshot built from the import <paramref name="importId"/>, or from a catalog with no completed import when it is null.</summary>
    public static void CatalogRulesSupportSnapshotBuilt(ILogger logger, Guid? importId, int cardCount, double elapsedMs)
    {
        LogCatalogRulesSupportSnapshotBuilt(
            logger,
            CatalogRulesSupportTraceId,
            CatalogRulesSupportRoute,
            "built",
            importId,
            cardCount,
            elapsedMs);
    }

    /// <summary>
    /// A failed build, remembered against <paramref name="importId"/> as its
    /// <paramref name="failureCount"/>th failure and answered until <paramref name="backoffSeconds"/>
    /// pass. Its outcome is the answer, <c>catalog_unavailable</c> or <c>snapshot_failed</c>, and
    /// the exception is named by its type only.
    /// </summary>
    public static void CatalogRulesSupportSnapshotFailed(
        ILogger logger,
        Guid? importId,
        int failureCount,
        double backoffSeconds,
        string outcome,
        string errorType,
        double elapsedMs)
    {
        LogCatalogRulesSupportSnapshotFailed(
            logger,
            CatalogRulesSupportTraceId,
            CatalogRulesSupportRoute,
            OneOf(outcome, RulesSupportSnapshotFailureOutcomes),
            importId,
            failureCount,
            backoffSeconds,
            ErrorTypeToken(errorType),
            elapsedMs);
    }

    [LoggerMessage(EventId = 1510, EventName = "CatalogRulesSupportSnapshotBuilt", Level = LogLevel.Information,
        Message = "Rules support snapshot built traceId={traceId} route={route} outcome={outcome} importId={importId} cardCount={cardCount} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogRulesSupportSnapshotBuilt(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        Guid? importId,
        int cardCount,
        double elapsedMs);

    [LoggerMessage(EventId = 1511, EventName = "CatalogRulesSupportSnapshotFailed", Level = LogLevel.Error,
        Message = "Rules support snapshot failed traceId={traceId} route={route} outcome={outcome} importId={importId} failureCount={failureCount} backoffSeconds={backoffSeconds} errorType={errorType} elapsedMs={elapsedMs}")]
    private static partial void LogCatalogRulesSupportSnapshotFailed(
        ILogger logger,
        string traceId,
        string route,
        string outcome,
        Guid? importId,
        int failureCount,
        double backoffSeconds,
        string errorType,
        double elapsedMs);
}
