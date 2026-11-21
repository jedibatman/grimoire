using System.ComponentModel;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Catalog.Internal.Jobs;
using Grimoire.Server.Features.Catalog.Internal.Summaries;
using SummaryRecord = Grimoire.Server.Features.Catalog.Internal.Summaries.CatalogRefreshJobSummary;

namespace Grimoire.Server.Features.Catalog.Internal.Admin;

// Transport DTOs for the two administrator transports (design Decision 11). Their type names
// are the OpenAPI schema names: the public /api/v1 document gets the snake_case
// CatalogImportRequest and CatalogRefreshJobSummary, and the application document gets the
// camelCase Admin* records. Each is a field-for-field copy of the internal records under
// Summaries, with the same nullability; every member is always written, null included.

/// <summary>The two refresh sources an import may name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogImportSource>))]
internal enum CatalogImportSource
{
    [JsonStringEnumMemberName("seed")]
    Seed,

    [JsonStringEnumMemberName("snapshot")]
    Snapshot
}

/// <summary>
/// Documents the <c>POST /api/v1/admin/catalog/mtg/import</c> body. The handler binds the raw
/// JSON object loosely, so the runtime also accepts the baseline's loosely typed values:
/// <c>source</c> is trimmed and lowercased, <c>force</c> is true only for <c>true</c>,
/// <c>"true"</c>, <c>"1"</c>, or <c>1</c>, and a blank or non-string file is absent.
/// </summary>
internal sealed class CatalogImportRequest
{
    [JsonPropertyName("source")]
    public required CatalogImportSource Source { get; init; }

    [JsonPropertyName("force")]
    [DefaultValue(false)]
    public bool Force { get; init; }

    /// <summary>An absolute card file inside <c>Catalog:ImportDirectory</c>; snapshot only.</summary>
    [JsonPropertyName("from_file")]
    public string? FromFile { get; init; }

    /// <summary>An absolute sets file inside <c>Catalog:ImportDirectory</c>; snapshot only.</summary>
    [JsonPropertyName("sets_from_file")]
    public string? SetsFromFile { get; init; }
}

/// <summary>The job summary domains.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CatalogRefreshJobDomain>))]
internal enum CatalogRefreshJobDomain
{
    [JsonStringEnumMemberName("card_data")]
    CardData,

    [JsonStringEnumMemberName("pricing")]
    Pricing
}

/// <summary>The <c>202</c> body of the public import: the job summary under <c>data</c>.</summary>
internal sealed record CatalogRefreshJobResponse(
    [property: JsonPropertyName("data")] CatalogRefreshJobSummary Data);

/// <summary>
/// The <c>422</c> body of the public import: each refused field's messages under
/// <c>errors</c>, keyed <c>source_kind</c>, <c>from_file</c>, or <c>sets_from_file</c>.
/// </summary>
internal sealed record PublicApiValidationErrorResponse(
    [property: JsonPropertyName("errors")] IReadOnlyDictionary<string, IReadOnlyList<string>> Errors);

/// <summary>
/// The public, snake_case job summary: every field of the baseline contract, always present,
/// with JSON null where there is no value or linked audit.
/// </summary>
internal sealed record CatalogRefreshJobSummary(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("domain")] CatalogRefreshJobDomain Domain,
    [property: JsonPropertyName("domain_label")] string DomainLabel,
    [property: JsonPropertyName("operation")] string Operation,
    [property: JsonPropertyName("operation_label")] string OperationLabel,
    [property: JsonPropertyName("queue")] string Queue,
    [property: JsonPropertyName("worker")] string Worker,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("state_label")] string StateLabel,
    [property: JsonPropertyName("source_kind")] string? SourceKind,
    [property: JsonPropertyName("attempt")] int Attempt,
    [property: JsonPropertyName("max_attempts")] int MaxAttempts,
    [property: JsonPropertyName("conflict")] bool Conflict,
    [property: JsonPropertyName("inserted_at")] DateTimeOffset? InsertedAt,
    [property: JsonPropertyName("scheduled_at")] DateTimeOffset? ScheduledAt,
    [property: JsonPropertyName("attempted_at")] DateTimeOffset? AttemptedAt,
    [property: JsonPropertyName("cancelled_at")] DateTimeOffset? CancelledAt,
    [property: JsonPropertyName("completed_at")] DateTimeOffset? CompletedAt,
    [property: JsonPropertyName("discarded_at")] DateTimeOffset? DiscardedAt,
    [property: JsonPropertyName("last_error")] string? LastError,
    [property: JsonPropertyName("import_id")] Guid? ImportId,
    [property: JsonPropertyName("import_status")] string? ImportStatus,
    [property: JsonPropertyName("import_started_at")] DateTimeOffset? ImportStartedAt,
    [property: JsonPropertyName("import_finished_at")] DateTimeOffset? ImportFinishedAt,
    [property: JsonPropertyName("import_source_updated_at")] DateTimeOffset? ImportSourceUpdatedAt,
    [property: JsonPropertyName("import_sets_updated_at")] DateTimeOffset? ImportSetsUpdatedAt,
    [property: JsonPropertyName("import_error_summary")] string? ImportErrorSummary,
    [property: JsonPropertyName("import_warning_summary")] string? ImportWarningSummary,
    [property: JsonPropertyName("import_card_count")] int? ImportCardCount,
    [property: JsonPropertyName("import_oracle_count")] int? ImportOracleCount,
    [property: JsonPropertyName("import_print_count")] int? ImportPrintCount,
    [property: JsonPropertyName("import_set_count")] int? ImportSetCount,
    [property: JsonPropertyName("import_skipped_count")] int? ImportSkippedCount,
    [property: JsonPropertyName("pricing_refresh_id")] Guid? PricingRefreshId,
    [property: JsonPropertyName("pricing_refresh_status")] string? PricingRefreshStatus,
    [property: JsonPropertyName("pricing_refresh_started_at")] DateTimeOffset? PricingRefreshStartedAt,
    [property: JsonPropertyName("pricing_refresh_finished_at")] DateTimeOffset? PricingRefreshFinishedAt,
    [property: JsonPropertyName("pricing_refresh_error_summary")] string? PricingRefreshErrorSummary,
    [property: JsonPropertyName("pricing_refresh_matched_print_count")] int? PricingRefreshMatchedPrintCount,
    [property: JsonPropertyName("pricing_refresh_updated_print_count")] int? PricingRefreshUpdatedPrintCount,
    [property: JsonPropertyName("pricing_refresh_missing_print_count")] int? PricingRefreshMissingPrintCount)
{
    public static CatalogRefreshJobSummary From(SummaryRecord summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return new CatalogRefreshJobSummary(
            summary.Id,
            CatalogAdminDomains.Public(summary),
            summary.DomainLabel,
            summary.Operation,
            summary.OperationLabel,
            summary.Queue,
            summary.Worker,
            summary.State,
            summary.StateLabel,
            summary.SourceKind,
            summary.Attempt,
            summary.MaxAttempts,
            summary.Conflict,
            summary.InsertedAt,
            summary.ScheduledAt,
            summary.AttemptedAt,
            summary.CancelledAt,
            summary.CompletedAt,
            summary.DiscardedAt,
            summary.LastError,
            summary.ImportId,
            summary.ImportStatus,
            summary.ImportStartedAt,
            summary.ImportFinishedAt,
            summary.ImportSourceUpdatedAt,
            summary.ImportSetsUpdatedAt,
            summary.ImportErrorSummary,
            summary.ImportWarningSummary,
            summary.ImportCardCount,
            summary.ImportOracleCount,
            summary.ImportPrintCount,
            summary.ImportSetCount,
            summary.ImportSkippedCount,
            summary.PricingRefreshId,
            summary.PricingRefreshStatus,
            summary.PricingRefreshStartedAt,
            summary.PricingRefreshFinishedAt,
            summary.PricingRefreshErrorSummary,
            summary.PricingRefreshMatchedPrintCount,
            summary.PricingRefreshUpdatedPrintCount,
            summary.PricingRefreshMissingPrintCount);
    }
}

/// <summary>The domain of a summary, which describes only catalog and pricing refresh jobs.</summary>
internal static class CatalogAdminDomains
{
    public static CatalogRefreshJobDomain Public(SummaryRecord summary) => summary.Worker switch
    {
        CatalogJobKinds.RefreshKind => CatalogRefreshJobDomain.CardData,
        CatalogJobKinds.PricingRefreshKind => CatalogRefreshJobDomain.Pricing,
        _ => throw new InvalidOperationException("Administrator summaries describe only catalog and pricing refresh jobs.")
    };

    public static AdminCatalogJobDomain Browser(SummaryRecord summary) => Public(summary) switch
    {
        CatalogRefreshJobDomain.CardData => AdminCatalogJobDomain.CardData,
        _ => AdminCatalogJobDomain.Pricing
    };
}

/// <summary>The two refresh sources a browser import may name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AdminCatalogImportSource>))]
internal enum AdminCatalogImportSource
{
    [JsonStringEnumMemberName("seed")]
    Seed,

    [JsonStringEnumMemberName("snapshot")]
    Snapshot
}

/// <summary>
/// Documents the <c>POST /app-api/admin/catalog/mtg/import</c> body, bound loosely with the
/// same normalization as the public import.
/// </summary>
internal sealed class AdminCatalogImportRequest
{
    public required AdminCatalogImportSource Source { get; init; }

    [DefaultValue(false)]
    public bool Force { get; init; }

    /// <summary>An absolute card file inside <c>Catalog:ImportDirectory</c>; snapshot only.</summary>
    public string? FromFile { get; init; }

    /// <summary>An absolute sets file inside <c>Catalog:ImportDirectory</c>; snapshot only.</summary>
    public string? SetsFromFile { get; init; }
}

/// <summary>The browser job summary domains.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<AdminCatalogJobDomain>))]
internal enum AdminCatalogJobDomain
{
    [JsonStringEnumMemberName("card_data")]
    CardData,

    [JsonStringEnumMemberName("pricing")]
    Pricing
}

/// <summary>The browser job summary: the public summary's data in camelCase.</summary>
internal sealed record AdminCatalogJobSummary(
    long Id,
    AdminCatalogJobDomain Domain,
    string DomainLabel,
    string Operation,
    string OperationLabel,
    string Queue,
    string Worker,
    string State,
    string StateLabel,
    string? SourceKind,
    int Attempt,
    int MaxAttempts,
    bool Conflict,
    DateTimeOffset? InsertedAt,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset? AttemptedAt,
    DateTimeOffset? CancelledAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? DiscardedAt,
    string? LastError,
    Guid? ImportId,
    string? ImportStatus,
    DateTimeOffset? ImportStartedAt,
    DateTimeOffset? ImportFinishedAt,
    DateTimeOffset? ImportSourceUpdatedAt,
    DateTimeOffset? ImportSetsUpdatedAt,
    string? ImportErrorSummary,
    string? ImportWarningSummary,
    int? ImportCardCount,
    int? ImportOracleCount,
    int? ImportPrintCount,
    int? ImportSetCount,
    int? ImportSkippedCount,
    Guid? PricingRefreshId,
    string? PricingRefreshStatus,
    DateTimeOffset? PricingRefreshStartedAt,
    DateTimeOffset? PricingRefreshFinishedAt,
    string? PricingRefreshErrorSummary,
    int? PricingRefreshMatchedPrintCount,
    int? PricingRefreshUpdatedPrintCount,
    int? PricingRefreshMissingPrintCount)
{
    public static AdminCatalogJobSummary From(SummaryRecord summary)
    {
        ArgumentNullException.ThrowIfNull(summary);

        return new AdminCatalogJobSummary(
            summary.Id,
            CatalogAdminDomains.Browser(summary),
            summary.DomainLabel,
            summary.Operation,
            summary.OperationLabel,
            summary.Queue,
            summary.Worker,
            summary.State,
            summary.StateLabel,
            summary.SourceKind,
            summary.Attempt,
            summary.MaxAttempts,
            summary.Conflict,
            summary.InsertedAt,
            summary.ScheduledAt,
            summary.AttemptedAt,
            summary.CancelledAt,
            summary.CompletedAt,
            summary.DiscardedAt,
            summary.LastError,
            summary.ImportId,
            summary.ImportStatus,
            summary.ImportStartedAt,
            summary.ImportFinishedAt,
            summary.ImportSourceUpdatedAt,
            summary.ImportSetsUpdatedAt,
            summary.ImportErrorSummary,
            summary.ImportWarningSummary,
            summary.ImportCardCount,
            summary.ImportOracleCount,
            summary.ImportPrintCount,
            summary.ImportSetCount,
            summary.ImportSkippedCount,
            summary.PricingRefreshId,
            summary.PricingRefreshStatus,
            summary.PricingRefreshStartedAt,
            summary.PricingRefreshFinishedAt,
            summary.PricingRefreshErrorSummary,
            summary.PricingRefreshMatchedPrintCount,
            summary.PricingRefreshUpdatedPrintCount,
            summary.PricingRefreshMissingPrintCount);
    }

    public static IReadOnlyList<AdminCatalogJobSummary> FromAll(IReadOnlyList<SummaryRecord> summaries) =>
        [.. summaries.Select(From)];
}

/// <summary>
/// The <c>409</c> body of retry and cancel. On <c>urn:grimoire:problem:job-ineligible</c> it
/// carries <c>job</c>, the job's current summary; the <c>principal-changed</c> <c>409</c>
/// carries only the first five members, so the document lists <c>job</c> as optional. A
/// <c>job-ineligible</c> answer always carries it.
/// </summary>
internal sealed record AdminJobIneligibleProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId)
{
    /// <summary>Present only on <c>urn:grimoire:problem:job-ineligible</c>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdminCatalogJobSummary? Job { get; init; }
}

/// <summary><c>POST /app-api/admin/operations/console</c>: the three catalog sections.</summary>
internal sealed record AdminConsole(
    AdminConsoleRefreshHealthSection RefreshHealth,
    AdminConsoleCardDataSection CardData,
    AdminConsolePricingSection Pricing)
{
    public static AdminConsole From(CatalogConsoleState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        return new AdminConsole(
            new AdminConsoleRefreshHealthSection(
                state.RefreshHealth.Value is { } health ? AdminRefreshHealth.From(health) : null,
                state.RefreshHealth.Degraded),
            new AdminConsoleCardDataSection(
                state.CardData.Value is { } cardData ? AdminCardDataSection.From(cardData) : null,
                state.CardData.Degraded),
            new AdminConsolePricingSection(
                state.Pricing.Value is { } pricing ? AdminPricingSection.From(pricing) : null,
                state.Pricing.Degraded));
    }
}

/// <summary>The refresh-health section, or <c>degraded</c> with no value.</summary>
internal sealed record AdminConsoleRefreshHealthSection(AdminRefreshHealth? Value, bool Degraded);

/// <summary>The card-data section, or <c>degraded</c> with no value.</summary>
internal sealed record AdminConsoleCardDataSection(AdminCardDataSection? Value, bool Degraded);

/// <summary>The pricing section, or <c>degraded</c> with no value.</summary>
internal sealed record AdminConsolePricingSection(AdminPricingSection? Value, bool Degraded);

/// <summary>One row per refresh domain, card data then pricing.</summary>
internal sealed record AdminRefreshHealth(IReadOnlyList<AdminRefreshDomainSummary> Domains)
{
    public static AdminRefreshHealth From(CatalogRefreshHealth health) =>
        new([.. health.Domains.Select(AdminRefreshDomainSummary.From)]);
}

/// <summary>A refresh domain's freshness, latest success, open failures, and queue counts.</summary>
internal sealed record AdminRefreshDomainSummary(
    string Domain,
    string DomainLabel,
    string RefreshLabel,
    string FreshnessStatus,
    DateTimeOffset? LatestSuccessAt,
    DateTimeOffset? LatestSuccessSourceUpdatedAt,
    string? LatestSuccessRecordStatus,
    int OpenFailureCount,
    IReadOnlyList<AdminCatalogJobSummary> OpenFailures,
    AdminRefreshQueueState QueueState)
{
    public static AdminRefreshDomainSummary From(CatalogRefreshDomainSummary domain) => new(
        domain.Domain,
        domain.DomainLabel,
        domain.RefreshLabel,
        domain.FreshnessStatus,
        domain.LatestSuccessAt,
        domain.LatestSuccessSourceUpdatedAt,
        domain.LatestSuccessRecordStatus,
        domain.OpenFailureCount,
        AdminCatalogJobSummary.FromAll(domain.OpenFailures),
        new AdminRefreshQueueState(
            domain.QueueState.QueuedCount,
            domain.QueueState.ScheduledCount,
            domain.QueueState.RunningCount,
            domain.QueueState.ActiveCount));
}

/// <summary>A refresh domain's queue counts.</summary>
internal sealed record AdminRefreshQueueState(int QueuedCount, int ScheduledCount, int RunningCount, int ActiveCount);

/// <summary>The card-data section.</summary>
internal sealed record AdminCardDataSection(
    AdminSnapshotFreshness SnapshotFreshness,
    AdminCatalogJobSummary? LatestSnapshotAttempt,
    IReadOnlyList<AdminCatalogJobSummary> RecentJobs,
    string SnapshotScheduleCron,
    string SignalScheduleCron,
    AdminSignalEvidenceSection SignalEvidence)
{
    public static AdminCardDataSection From(CatalogCardDataSection section) => new(
        AdminSnapshotFreshness.From(section.SnapshotFreshness),
        section.LatestSnapshotAttempt is { } latest ? AdminCatalogJobSummary.From(latest) : null,
        AdminCatalogJobSummary.FromAll(section.RecentJobs),
        section.SnapshotScheduleCron,
        section.SignalScheduleCron,
        new AdminSignalEvidenceSection(
            [.. section.SignalEvidence.RecentEvaluations.Select(AdminSignalEvidence.From)],
            section.SignalEvidence.Degraded));
}

/// <summary>The latest completed snapshot import's freshness and record fields.</summary>
internal sealed record AdminSnapshotFreshness(
    string Status,
    DateTimeOffset? LastRefreshedAt,
    DateTimeOffset? StaleAt,
    long StaleAfterSeconds,
    Guid? ImportId,
    string? ImportStatus,
    string? SourceKind,
    DateTimeOffset? SourceUpdatedAt,
    DateTimeOffset? SetsUpdatedAt,
    int? OracleCount,
    int? PrintCount,
    int? SetCount,
    string? WarningSummary)
{
    public static AdminSnapshotFreshness From(CatalogSnapshotFreshness freshness) => new(
        freshness.Status,
        freshness.LastRefreshedAt,
        freshness.StaleAt,
        freshness.StaleAfterSeconds,
        freshness.ImportId,
        freshness.ImportStatus,
        freshness.SourceKind,
        freshness.SourceUpdatedAt,
        freshness.SetsUpdatedAt,
        freshness.OracleCount,
        freshness.PrintCount,
        freshness.SetCount,
        freshness.WarningSummary);
}

/// <summary>The smart-signal evidence, or <c>degraded</c> with no rows.</summary>
internal sealed record AdminSignalEvidenceSection(IReadOnlyList<AdminSignalEvidence> RecentEvaluations, bool Degraded);

/// <summary>One refresh signal evaluation, with its snapshot job's summary when that job still exists.</summary>
internal sealed record AdminSignalEvidence(
    Guid Id,
    string Decision,
    IReadOnlyList<string> SignalKeys,
    string ReasonSummary,
    string? ErrorSummary,
    DateTimeOffset? ObservedBulkUpdatedAt,
    long? ObservedBulkSize,
    DateTimeOffset? ObservedSetsUpdatedAt,
    IReadOnlyList<string> ObservedSetCodes,
    long? SnapshotJobId,
    AdminCatalogJobSummary? SnapshotJob,
    DateTimeOffset EvaluatedAt,
    DateTimeOffset InsertedAt)
{
    public static AdminSignalEvidence From(CatalogSignalEvidence evidence) => new(
        evidence.Id,
        evidence.Decision,
        evidence.SignalKeys,
        evidence.ReasonSummary,
        evidence.ErrorSummary,
        evidence.ObservedBulkUpdatedAt,
        evidence.ObservedBulkSize,
        evidence.ObservedSetsUpdatedAt,
        evidence.ObservedSetCodes,
        evidence.SnapshotJobId,
        evidence.SnapshotJob is { } job ? AdminCatalogJobSummary.From(job) : null,
        evidence.EvaluatedAt,
        evidence.InsertedAt);
}

/// <summary>The pricing section.</summary>
internal sealed record AdminPricingSection(
    bool CatalogReady,
    AdminPricingFreshness Freshness,
    string ScheduleCron,
    AdminPricingAttempt? LatestAttempt,
    IReadOnlyList<AdminCatalogJobSummary> RecentJobs)
{
    public static AdminPricingSection From(CatalogPricingSection section) => new(
        section.CatalogReady,
        new AdminPricingFreshness(
            section.Freshness.Status,
            section.Freshness.RefreshId,
            section.Freshness.RefreshStatus,
            section.Freshness.LastRefreshedAt,
            section.Freshness.StaleAt,
            section.Freshness.StaleAfterSeconds,
            section.Freshness.SourceUpdatedAt),
        section.ScheduleCron,
        section.LatestAttempt is { } attempt ? AdminPricingAttempt.From(attempt) : null,
        AdminCatalogJobSummary.FromAll(section.RecentJobs));
}

/// <summary>The latest completed or skipped pricing refresh's freshness and record fields.</summary>
internal sealed record AdminPricingFreshness(
    string Status,
    Guid? RefreshId,
    string? RefreshStatus,
    DateTimeOffset? LastRefreshedAt,
    DateTimeOffset? StaleAt,
    long StaleAfterSeconds,
    DateTimeOffset? SourceUpdatedAt);

/// <summary>The latest pricing refresh attempt of any status.</summary>
internal sealed record AdminPricingAttempt(
    Guid Id,
    string Status,
    string? DownloadUri,
    DateTimeOffset? SourceUpdatedAt,
    long? Size,
    int? MatchedPrintCount,
    int? UpdatedPrintCount,
    int? MissingPrintCount,
    string? ErrorSummary,
    long? JobId,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt)
{
    public static AdminPricingAttempt From(CatalogPricingAttempt attempt) => new(
        attempt.Id,
        attempt.Status,
        attempt.DownloadUri,
        attempt.SourceUpdatedAt,
        attempt.Size,
        attempt.MatchedPrintCount,
        attempt.UpdatedPrintCount,
        attempt.MissingPrintCount,
        attempt.ErrorSummary,
        attempt.JobId,
        attempt.StartedAt,
        attempt.FinishedAt);
}
