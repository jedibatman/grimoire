namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Reserved event blocks for catalog operations and durable jobs
/// (migrate-catalog-ingestion-operations design Decision 13). No event is declared yet;
/// each lane adds its events inside the sub-block its brief assigns.
/// <list type="bullet">
/// <item><c>1500</c>–<c>1599</c>, catalog operations: import prepared, skipped, completed,
/// and failed; bootstrap no-op; pricing; and the signal decision.</item>
/// <item><c>1600</c>–<c>1699</c>, jobs: enqueued, conflict, claimed, completed, retry
/// scheduled, discarded, cancelled, recovered, reconciled, pruned, and administrator
/// action.</item>
/// </list>
/// Events carry the job id, kind, queue, attempt, audit id, counts, and elapsed time;
/// never a payload, file contents, a server-local path beyond its base name, or
/// connection details.
/// </summary>
internal static partial class TargetDiagnosticEvents
{
    /// <summary>The first event id of the catalog operations block.</summary>
    internal const int CatalogOperationsFirstEventId = 1500;

    /// <summary>The last event id of the catalog operations block.</summary>
    internal const int CatalogOperationsLastEventId = 1599;

    /// <summary>The first event id of the jobs block.</summary>
    internal const int JobsFirstEventId = 1600;

    /// <summary>The last event id of the jobs block.</summary>
    internal const int JobsLastEventId = 1699;
}
