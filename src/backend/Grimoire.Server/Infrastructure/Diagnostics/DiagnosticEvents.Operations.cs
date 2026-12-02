namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Reserved event blocks for catalog operations and durable jobs. Each catalog
/// operations file adds its events inside its own sub-block.
/// <list type="bullet">
/// <item><c>1500</c>–<c>1599</c>, catalog operations: the rules support manifest's load and
/// unavailability; the rules support snapshot's build and failure; import prepared, skipped,
/// completed, and failed; bootstrap no-op; pricing; and the signal decision.</item>
/// <item><c>1600</c>–<c>1699</c>, jobs: enqueued, conflict, claimed, completed, retry
/// scheduled, discarded, cancelled, recovered, reconciled, pruned, and administrator
/// action. The Operations runtime declares <c>1600</c>–<c>1619</c> below.</item>
/// </list>
/// Events carry the job id, kind, queue, attempt, audit id, counts, and elapsed time;
/// never a payload, file contents, a server-local path beyond its base name, or
/// connection details.
/// </summary>
internal static partial class DiagnosticEvents
{
    /// <summary>The first event id of the catalog operations block.</summary>
    internal const int CatalogOperationsFirstEventId = 1500;

    /// <summary>The last event id of the catalog operations block.</summary>
    internal const int CatalogOperationsLastEventId = 1599;

    // Sub-blocks of the catalog operations block: catalog support 1500–1509, rules support
    // snapshots 1510–1519, administrator actions 1520–1549, ingestion 1550–1579, and recurring
    // work 1580–1599.

    /// <summary>The first event id of the catalog support sub-block (<c>DiagnosticEvents.CatalogSupport.cs</c>).</summary>
    internal const int CatalogSupportFirstEventId = 1500;

    /// <summary>The last event id of the catalog support sub-block.</summary>
    internal const int CatalogSupportLastEventId = 1509;

    /// <summary>The first event id of the rules support snapshot sub-block (<c>DiagnosticEvents.CatalogRulesSupport.cs</c>).</summary>
    internal const int CatalogRulesSupportFirstEventId = 1510;

    /// <summary>The last event id of the rules support snapshot sub-block.</summary>
    internal const int CatalogRulesSupportLastEventId = 1519;

    /// <summary>The first event id of the administrator-action sub-block (<c>DiagnosticEvents.CatalogAdmin.cs</c>).</summary>
    internal const int CatalogAdminFirstEventId = 1520;

    /// <summary>The last event id of the administrator-action sub-block.</summary>
    internal const int CatalogAdminLastEventId = 1549;

    /// <summary>The first event id of the ingestion sub-block (<c>DiagnosticEvents.CatalogIngestion.cs</c>).</summary>
    internal const int CatalogIngestionFirstEventId = 1550;

    /// <summary>The last event id of the ingestion sub-block.</summary>
    internal const int CatalogIngestionLastEventId = 1579;

    /// <summary>The first event id of the recurring-work sub-block (<c>DiagnosticEvents.CatalogRecurring.cs</c>).</summary>
    internal const int CatalogRecurringFirstEventId = 1580;

    /// <summary>The last event id of the recurring-work sub-block.</summary>
    internal const int CatalogRecurringLastEventId = 1599;

    /// <summary>The first event id of the jobs block.</summary>
    internal const int JobsFirstEventId = 1600;

    /// <summary>The last event id of the jobs block.</summary>
    internal const int JobsLastEventId = 1699;

    /// <summary>
    /// The logger category of job events. Each records fixed outcome tokens, the job id, kind,
    /// queue, attempt, counts, and elapsed time; never arguments, errors, or connection details.
    /// </summary>
    public const string JobsCategory = "Grimoire.Server.Jobs";

    private const string JobsTraceId = "job";

    public static void JobEnqueued(ILogger logger, long jobId, string kind, string queue, bool conflict)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        if (conflict)
        {
            LogJobEnqueueReused(logger, JobsTraceId, "jobs_enqueue", "conflict", jobId, safeKind, safeQueue, null, 0);
        }
        else
        {
            LogJobEnqueued(logger, JobsTraceId, "jobs_enqueue", "enqueued", jobId, safeKind, safeQueue, 0, 0);
        }
    }

    public static void JobClaimed(ILogger logger, long jobId, string kind, string queue, int attempt, bool recovering)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobClaimed(logger, JobsTraceId, "jobs_run", recovering ? "claimed_recovering" : "claimed", jobId, safeKind, safeQueue, attempt, 0);
    }

    public static void JobCompleted(ILogger logger, long jobId, string kind, string queue, int attempt, double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobCompleted(logger, JobsTraceId, "jobs_run", "completed", jobId, safeKind, safeQueue, attempt, elapsedMs);
    }

    /// <summary>A failed attempt, retried (<c>retryable</c>) or discarded, with why it failed as a fixed token.</summary>
    public static void JobAttemptFailed(
        ILogger logger,
        long jobId,
        string kind,
        string queue,
        int attempt,
        string reason,
        bool discarded,
        double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeReason = SafeJobToken(reason);
        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        if (discarded)
        {
            LogJobDiscarded(logger, JobsTraceId, "jobs_run", safeReason, jobId, safeKind, safeQueue, attempt, elapsedMs);
        }
        else
        {
            LogJobRetryScheduled(logger, JobsTraceId, "jobs_run", safeReason, jobId, safeKind, safeQueue, attempt, elapsedMs);
        }
    }

    public static void JobCancelled(ILogger logger, long jobId, string kind, string queue, int attempt, string outcome)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeOutcome = SafeJobToken(outcome);
        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobCancelled(logger, JobsTraceId, "jobs_run", safeOutcome, jobId, safeKind, safeQueue, attempt, 0);
    }

    /// <summary>A stopped attempt recorded by a recovering fire or the reconciler.</summary>
    public static void JobStoppedAttemptRecorded(ILogger logger, long jobId, string kind, string queue, int attempt, string source)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeSource = SafeJobToken(source);
        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobStoppedAttemptRecorded(logger, JobsTraceId, "jobs_recovery", safeSource, jobId, safeKind, safeQueue, attempt, 0);
    }

    public static void JobTriggerReconciled(ILogger logger, long jobId, string kind, string queue, int attempt)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobTriggerReconciled(logger, JobsTraceId, "jobs_reconcile", "trigger_recreated", jobId, safeKind, safeQueue, attempt, 0);
    }

    public static void JobsPruned(ILogger logger, long jobId, int deleted)
    {
        LogJobsPruned(logger, JobsTraceId, "jobs_prune", "completed", jobId, deleted);
    }

    /// <summary>An administrator retry or cancel and its outcome, with the actor token (<c>cli</c> or a user id).</summary>
    public static void JobAdministratorAction(ILogger logger, long jobId, string action, string actor, string outcome)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeJobToken(outcome);
        var safeAction = SafeJobToken(action);
        var safeActor = SafeActor(actor);

        LogJobAdministratorAction(logger, JobsTraceId, "jobs_admin", safeOutcome, jobId, safeAction, safeActor);
    }

    /// <summary>A fire that changed nothing: <c>duplicate</c>, <c>missing</c>, or <c>final_state</c>.</summary>
    public static void JobFireSkipped(ILogger logger, long jobId, int attempt, string outcome)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var safeOutcome = SafeJobToken(outcome);

        LogJobFireSkipped(logger, JobsTraceId, "jobs_run", safeOutcome, jobId, attempt);
    }

    public static void JobAttemptInterrupted(ILogger logger, long jobId, string kind, string queue, int attempt)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobAttemptInterrupted(logger, JobsTraceId, "jobs_run", "interrupted", jobId, safeKind, safeQueue, attempt, 0);
    }

    public static void JobAttemptLost(ILogger logger, long jobId, string kind, string queue, int attempt)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        var safeKind = SafeJobToken(kind);
        var safeQueue = SafeJobToken(queue);

        LogJobAttemptLost(logger, JobsTraceId, "jobs_run", "lost", jobId, safeKind, safeQueue, attempt, 0);
    }

    public static void OperationsWorkerStarted(ILogger logger, int schedules)
    {
        LogOperationsWorkerStarted(logger, JobsTraceId, "worker", "started", schedules);
    }

    /// <summary>A standalone final write that still failed after <paramref name="retries"/> transient retries.</summary>
    public static void JobFinalWriteFailed(ILogger logger, long jobId, int attempt, int retries)
    {
        LogJobFinalWriteFailed(logger, JobsTraceId, "jobs_run", "final_write_failed", jobId, attempt, retries);
    }

    /// <summary>
    /// A reconciler phase that failed: <c>scheduler</c>, <c>errored_triggers</c>,
    /// <c>lost_triggers</c>, or <c>stuck_attempts</c>. The other phases still run.
    /// </summary>
    public static void JobReconcilerFailed(ILogger logger, string phase)
    {
        LogJobReconcilerFailed(logger, JobsTraceId, "jobs_reconcile", "phase_failed", SafeJobToken(phase));
    }

    /// <summary>
    /// A trigger Quartz.NET left in its <c>ERROR</c> state, which never fires, removed by the
    /// reconciler so the lost-trigger or stuck-attempt rule recovers the job. <c>trigger</c> is
    /// <c>attempt</c> or <c>recovery</c>; the job id is <c>0</c> when the trigger names none.
    /// </summary>
    public static void JobErroredTriggerRemoved(ILogger logger, long jobId, int attempt, string trigger)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        LogJobErroredTriggerRemoved(logger, JobsTraceId, "jobs_reconcile", "errored_trigger_removed", jobId, attempt, SafeJobToken(trigger));
    }

    /// <summary>A transient database error at worker start, retried after <paramref name="delayMs"/>.</summary>
    public static void OperationsWorkerStartRetried(ILogger logger, int retry, double delayMs)
    {
        LogOperationsWorkerStartRetried(logger, JobsTraceId, "worker", "start_retried", retry, delayMs);
    }

    public static void StaleJobsDiscarded(ILogger logger, int discarded)
    {
        LogStaleJobsDiscarded(logger, JobsTraceId, "jobs_stale_scan", "completed", discarded);
    }

    [LoggerMessage(EventId = 1600, EventName = "JobEnqueued", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobEnqueued(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int? attempt, double elapsedMs);

    [LoggerMessage(EventId = 1601, EventName = "JobEnqueueReused", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobEnqueueReused(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int? attempt, double elapsedMs);

    [LoggerMessage(EventId = 1602, EventName = "JobClaimed", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobClaimed(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1603, EventName = "JobCompleted", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobCompleted(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1604, EventName = "JobRetryScheduled", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobRetryScheduled(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1605, EventName = "JobDiscarded", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobDiscarded(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1606, EventName = "JobCancelled", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobCancelled(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1607, EventName = "JobStoppedAttemptRecorded", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobStoppedAttemptRecorded(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1608, EventName = "JobTriggerReconciled", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobTriggerReconciled(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1609, EventName = "JobsPruned", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} deleted={deleted}")]
    private static partial void LogJobsPruned(ILogger logger, string traceId, string route, string outcome, long jobId, int deleted);

    [LoggerMessage(EventId = 1610, EventName = "JobAdministratorAction", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} action={action} actor={actor}")]
    private static partial void LogJobAdministratorAction(ILogger logger, string traceId, string route, string outcome, long jobId, string action, string actor);

    [LoggerMessage(EventId = 1611, EventName = "JobFireSkipped", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} attempt={attempt}")]
    private static partial void LogJobFireSkipped(ILogger logger, string traceId, string route, string outcome, long jobId, int attempt);

    [LoggerMessage(EventId = 1612, EventName = "JobAttemptInterrupted", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobAttemptInterrupted(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1613, EventName = "JobAttemptLost", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} kind={kind} queue={queue} attempt={attempt} elapsedMs={elapsedMs}")]
    private static partial void LogJobAttemptLost(ILogger logger, string traceId, string route, string outcome, long jobId, string kind, string queue, int attempt, double elapsedMs);

    [LoggerMessage(EventId = 1614, EventName = "OperationsWorkerStarted", Level = LogLevel.Information,
        Message = "Job traceId={traceId} route={route} outcome={outcome} schedules={schedules}")]
    private static partial void LogOperationsWorkerStarted(ILogger logger, string traceId, string route, string outcome, int schedules);

    [LoggerMessage(EventId = 1615, EventName = "JobFinalWriteFailed", Level = LogLevel.Error,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} attempt={attempt} retries={retries}")]
    private static partial void LogJobFinalWriteFailed(ILogger logger, string traceId, string route, string outcome, long jobId, int attempt, int retries);

    [LoggerMessage(EventId = 1616, EventName = "JobReconcilerFailed", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} phase={phase}")]
    private static partial void LogJobReconcilerFailed(ILogger logger, string traceId, string route, string outcome, string phase);

    [LoggerMessage(EventId = 1617, EventName = "StaleJobsDiscarded", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} discarded={discarded}")]
    private static partial void LogStaleJobsDiscarded(ILogger logger, string traceId, string route, string outcome, int discarded);

    [LoggerMessage(EventId = 1618, EventName = "JobErroredTriggerRemoved", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} jobId={jobId} attempt={attempt} trigger={trigger}")]
    private static partial void LogJobErroredTriggerRemoved(ILogger logger, string traceId, string route, string outcome, long jobId, int attempt, string trigger);

    [LoggerMessage(EventId = 1619, EventName = "OperationsWorkerStartRetried", Level = LogLevel.Warning,
        Message = "Job traceId={traceId} route={route} outcome={outcome} retry={retry} delayMs={delayMs}")]
    private static partial void LogOperationsWorkerStartRetried(ILogger logger, string traceId, string route, string outcome, int retry, double delayMs);

    /// <summary>A kind, queue, or outcome token: lower-case letters, digits, <c>_</c>, and <c>.</c>.</summary>
    private static string SafeJobToken(string value)
    {
        return value.Length is > 0 and <= 64 &&
               value.All(static character =>
                   character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '.')
            ? value
            : "unknown";
    }

    /// <summary>An actor token: <c>cli</c> or a user id.</summary>
    private static string SafeActor(string value)
    {
        return value.Length is > 0 and <= 64 &&
               value.All(static character =>
                   character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or ':')
            ? value
            : "unknown";
    }
}
