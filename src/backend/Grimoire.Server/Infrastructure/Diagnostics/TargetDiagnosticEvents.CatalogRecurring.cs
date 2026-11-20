namespace Grimoire.Server.Infrastructure.Diagnostics;

/// <summary>
/// Catalog recurring-work events, in the <c>1580</c>–<c>1599</c> sub-block of the catalog
/// operations block (migrate-catalog-ingestion-operations design Decision 13): pricing
/// refresh, refresh signal decisions, and the console read model's degraded sections. Lane R
/// owns this file. Events carry the job id, audit id, counts, elapsed time, and fixed outcome
/// tokens only: never payloads, file contents, full server-local paths, or set codes beyond
/// the bounded signal summary.
/// </summary>
internal static partial class TargetDiagnosticEvents;
