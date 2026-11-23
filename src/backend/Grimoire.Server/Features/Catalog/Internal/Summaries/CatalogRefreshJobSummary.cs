using System.Text.Json;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Persistence;
using Grimoire.Server.Features.Catalog.Internal.Rules;
using Grimoire.Server.Features.Operations.Contracts;

namespace Grimoire.Server.Features.Catalog.Internal.Summaries;

/// <summary>
/// The operator-facing summary of a catalog or pricing refresh job and its linked audit,
/// with exactly the fields of Phoenix <c>Grimoire.Operations.JobSummary.t()</c>. As design
/// Decision 10 sanctions, <see cref="Worker"/> is the job kind (<c>catalog.refresh</c> or
/// <c>catalog.pricing_refresh</c>) rather than an Oban worker module name. Slice 5 transports
/// serialize it.
/// </summary>
internal sealed record CatalogRefreshJobSummary
{
    public required long Id { get; init; }

    public required string Domain { get; init; }

    public required string DomainLabel { get; init; }

    public required string Operation { get; init; }

    public required string OperationLabel { get; init; }

    public required string Queue { get; init; }

    public required string Worker { get; init; }

    public required string State { get; init; }

    public required string StateLabel { get; init; }

    public string? SourceKind { get; init; }

    public required int Attempt { get; init; }

    public required int MaxAttempts { get; init; }

    public required bool Conflict { get; init; }

    public DateTimeOffset? InsertedAt { get; init; }

    public DateTimeOffset? ScheduledAt { get; init; }

    public DateTimeOffset? AttemptedAt { get; init; }

    public DateTimeOffset? CancelledAt { get; init; }

    public DateTimeOffset? CompletedAt { get; init; }

    public DateTimeOffset? DiscardedAt { get; init; }

    public string? LastError { get; init; }

    public Guid? ImportId { get; init; }

    public string? ImportStatus { get; init; }

    public DateTimeOffset? ImportStartedAt { get; init; }

    public DateTimeOffset? ImportFinishedAt { get; init; }

    public DateTimeOffset? ImportSourceUpdatedAt { get; init; }

    public DateTimeOffset? ImportSetsUpdatedAt { get; init; }

    public string? ImportErrorSummary { get; init; }

    public string? ImportWarningSummary { get; init; }

    public int? ImportCardCount { get; init; }

    public int? ImportOracleCount { get; init; }

    public int? ImportPrintCount { get; init; }

    public int? ImportSetCount { get; init; }

    public int? ImportSkippedCount { get; init; }

    public Guid? PricingRefreshId { get; init; }

    public string? PricingRefreshStatus { get; init; }

    public DateTimeOffset? PricingRefreshStartedAt { get; init; }

    public DateTimeOffset? PricingRefreshFinishedAt { get; init; }

    public string? PricingRefreshErrorSummary { get; init; }

    public int? PricingRefreshMatchedPrintCount { get; init; }

    public int? PricingRefreshUpdatedPrintCount { get; init; }

    public int? PricingRefreshMissingPrintCount { get; init; }

    /// <summary>
    /// Phoenix <c>from_records/2</c>: the job, and its linked import (a refresh job) or
    /// pricing refresh (a pricing job), when there is one. <paramref name="conflict"/> is set
    /// only by an enqueue that found the partition's incomplete job.
    /// </summary>
    public static CatalogRefreshJobSummary From(
        JobSummary job,
        CatalogImportRow? import = null,
        CatalogPricingRefreshRow? refresh = null,
        bool conflict = false)
    {
        ArgumentNullException.ThrowIfNull(job);

        var sourceKind = SourceKindOf(job.Args);
        var (domain, domainLabel, operation, operationLabel) = Metadata(job.Kind, sourceKind);
        return new CatalogRefreshJobSummary
        {
            Id = job.Id,
            Domain = domain,
            DomainLabel = domainLabel,
            Operation = operation,
            OperationLabel = operationLabel,
            Queue = job.Queue,
            Worker = job.Kind,
            State = job.State,
            StateLabel = LabelOf(job.State),
            SourceKind = sourceKind,
            Attempt = job.Attempt,
            MaxAttempts = job.MaxAttempts,
            Conflict = conflict,
            InsertedAt = job.InsertedAt,
            ScheduledAt = job.ScheduledAt,
            AttemptedAt = job.AttemptedAt,
            CancelledAt = job.CancelledAt,
            CompletedAt = job.CompletedAt,
            DiscardedAt = job.DiscardedAt,
            LastError = LastErrorOf(job, import?.ErrorSummary ?? refresh?.ErrorSummary),
            ImportId = import?.Id,
            ImportStatus = import?.Status,
            ImportStartedAt = CatalogFreshness.Utc(import?.StartedAt),
            ImportFinishedAt = CatalogFreshness.Utc(import?.FinishedAt),
            ImportSourceUpdatedAt = CatalogFreshness.Utc(import?.SourceUpdatedAt),
            ImportSetsUpdatedAt = CatalogFreshness.Utc(import?.SetsUpdatedAt),
            ImportErrorSummary = import?.ErrorSummary,
            ImportWarningSummary = import?.WarningSummary,
            ImportCardCount = import?.CardCount,
            ImportOracleCount = import?.OracleCount,
            ImportPrintCount = import?.PrintCount,
            ImportSetCount = import?.SetCount,
            ImportSkippedCount = import?.SkippedCount,
            PricingRefreshId = refresh?.Id,
            PricingRefreshStatus = refresh?.Status,
            PricingRefreshStartedAt = CatalogFreshness.Utc(refresh?.StartedAt),
            PricingRefreshFinishedAt = CatalogFreshness.Utc(refresh?.FinishedAt),
            PricingRefreshErrorSummary = refresh?.ErrorSummary,
            PricingRefreshMatchedPrintCount = refresh?.MatchedPrintCount,
            PricingRefreshUpdatedPrintCount = refresh?.UpdatedPrintCount,
            PricingRefreshMissingPrintCount = refresh?.MissingPrintCount
        };
    }

    /// <summary>Phoenix <c>activity_at/1</c>: the latest finish, else the latest start, else the insert.</summary>
    public DateTimeOffset? ActivityAt =>
        PricingRefreshFinishedAt ?? ImportFinishedAt ?? CompletedAt ?? DiscardedAt ?? CancelledAt ??
        PricingRefreshStartedAt ?? ImportStartedAt ?? AttemptedAt ?? ScheduledAt ?? InsertedAt;

    /// <summary>Phoenix <c>open_failure?/1</c>: retryable or discarded, or a failed audit.</summary>
    public bool IsOpenFailure =>
        State is JobStates.Retryable or JobStates.Discarded ||
        ImportStatus == CatalogAuditStatuses.Failed ||
        PricingRefreshStatus == CatalogAuditStatuses.Failed;

    /// <summary>Phoenix <c>error_summary/1</c>: the trimmed last error, or <see langword="null"/> when blank.</summary>
    public string? ErrorSummary =>
        LastError is { } error && UnicodeWhitespace.Trim(error) is { Length: > 0 } trimmed ? trimmed : null;

    /// <summary>Phoenix <c>Map.get(job.args, "source_kind")</c>, when it is a string.</summary>
    private static string? SourceKindOf(string argsJson)
    {
        try
        {
            using var document = JsonDocument.Parse(argsJson);
            return document.RootElement is { ValueKind: JsonValueKind.Object } root &&
                   root.TryGetProperty("source_kind", out var value) &&
                   value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Phoenix <c>operation_metadata/2</c>, keyed by job kind.</summary>
    private static (string Domain, string DomainLabel, string Operation, string OperationLabel) Metadata(string kind, string? sourceKind)
    {
        return kind switch
        {
            CatalogJobKinds.RefreshKind => ("card_data", "Card Data", "catalog_refresh", sourceKind switch
            {
                CatalogAuditValues.SeedSourceKind => "Seed refresh",
                CatalogAuditValues.SnapshotSourceKind => "Snapshot refresh",
                _ => "Catalog refresh"
            }),
            CatalogJobKinds.PricingRefreshKind => ("pricing", "Pricing", "pricing_refresh", "Pricing refresh"),
            _ => ("operations", "Operations", "maintenance_job", "Maintenance job")
        };
    }

    /// <summary>Phoenix <c>state_label/1</c>.</summary>
    private static string LabelOf(string state)
    {
        return state switch
        {
            JobStates.Available => "Queued",
            JobStates.Scheduled => "Scheduled",
            JobStates.Executing => "Running",
            JobStates.Retryable => "Retryable",
            JobStates.Completed => "Completed",
            JobStates.Cancelled => "Cancelled",
            JobStates.Discarded => "Discarded",
            _ => CatalogText.Capitalize(state)
        };
    }

    /// <summary>
    /// Phoenix <c>last_error/2</c>: the job's latest error; when there is none, a non-empty
    /// audit error summary.
    /// </summary>
    private static string? LastErrorOf(JobSummary job, string? auditError)
    {
        var latest = job.Errors.Count == 0 ? null : job.Errors[^1].Error;
        return latest ?? (string.IsNullOrEmpty(auditError) ? null : auditError);
    }
}
