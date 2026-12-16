using System.Text.Json.Serialization;
using Grimoire.Server.Features.Collection.Internal.Backup;
using Grimoire.Server.Features.Collection.Internal.Import;
using Grimoire.Server.Features.Collection.Internal.Portability;

namespace Grimoire.Server.Features.Collection.Internal.Http;

// The browser wire shapes of /app-api/collection/import/{format}/**. No public resource mirrors
// them, so every member is camelCase (the web serializer's default) and every enumerated value
// is its lowercase snake_case token. Issue detail keys are data tokens and stay as written.

/// <summary>
/// The preview envelope every format answers (design, Preview Body): the format, the mode, the
/// completeness, the preview fingerprint, the format's source hash, and one section per format,
/// of which exactly the one <see cref="Format"/> names is an object. The browser keeps the file
/// it chose and sends it again on apply; no source text comes back.
/// </summary>
internal sealed record CollectionImportPreviewResponse(
    string Format,
    string Mode,
    bool Complete,
    string PreviewFingerprint,
    string SourceHash,
    CollectionManaBoxCsvPreviewResponse? ManaBoxCsv,
    CollectionBackupPreviewResponse? GrimoireBackup)
{
    public static CollectionImportPreviewResponse From(string format, string mode, CollectionImportPlan plan) => plan switch
    {
        ManaBoxCsvImportPlan csv => new(
            format,
            mode,
            plan.Complete,
            plan.PreviewFingerprint,
            plan.SourceHash,
            CollectionManaBoxCsvPreviewResponse.From(csv.Preview),
            null),
        GrimoireBackupImportPlan backup => new(
            format,
            mode,
            plan.Complete,
            plan.PreviewFingerprint,
            plan.SourceHash,
            null,
            CollectionBackupPreviewResponse.From(backup.Backup)),
        _ => throw new InvalidOperationException("Unknown collection import plan.")
    };
}

/// <summary>The <c>manaBoxCsv</c> section: the totals, every data record, and every issue.</summary>
internal sealed record CollectionManaBoxCsvPreviewResponse(
    CollectionImportTotalsResponse Totals,
    IReadOnlyList<CollectionImportRowResponse> Rows,
    IReadOnlyList<CollectionImportIssueResponse> Issues)
{
    public static CollectionManaBoxCsvPreviewResponse From(CollectionImportPreview preview) => new(
        CollectionImportTotalsResponse.From(preview.Totals),
        [.. preview.Rows.Select(CollectionImportRowResponse.From)],
        [.. preview.Issues.Select(CollectionImportIssueResponse.From)]);
}

/// <summary>The preview totals; <see cref="ImportGroups"/> counts distinct (print, finish, condition) triples.</summary>
internal sealed record CollectionImportTotalsResponse(
    int RowsRead,
    int ImportableRows,
    int SkippedRows,
    int CopiesToAdd,
    int ImportGroups)
{
    public static CollectionImportTotalsResponse From(CollectionImportTotals totals) => new(
        totals.RowsRead,
        totals.ImportableRows,
        totals.SkippedRows,
        totals.CopiesToAdd,
        totals.ImportGroups);
}

/// <summary>
/// One data record: the source values as written, the resolved print (null when the record
/// did not resolve), and the mapped finish, condition, and copies (null when not mapped).
/// </summary>
internal sealed record CollectionImportRowResponse(
    int LineNumber,
    CollectionImportRowStatusToken Status,
    string SourceName,
    string SourceSetCode,
    string SourceCollectorNumber,
    CollectionImportPrintResponse? Print,
    string? Finish,
    string? Condition,
    int? Copies)
{
    public static CollectionImportRowResponse From(CollectionImportRow row) => new(
        row.LineNumber,
        row.Status == CollectionImportRowStatus.Importable
            ? CollectionImportRowStatusToken.Importable
            : CollectionImportRowStatusToken.Skipped,
        row.SourceName,
        row.SourceSetCode,
        row.SourceCollectorNumber,
        row.Print is { } print
            ? new CollectionImportPrintResponse(print.Id, print.Name, print.SetCode, print.CollectorNumber)
            : null,
        row.Finish,
        row.Condition,
        row.Copies);
}

/// <summary>A resolved catalog print with its canonical name, set code, and collector number.</summary>
internal sealed record CollectionImportPrintResponse(Guid Id, string Name, string SetCode, string CollectorNumber);

/// <summary>
/// One file-level or row issue. A file-level issue has no <see cref="LineNumber"/>.
/// <see cref="Details"/> keys are snake_case data tokens, written as-is.
/// </summary>
internal sealed record CollectionImportIssueResponse(
    CollectionImportIssueSeverityToken Severity,
    string Code,
    string Message,
    int? LineNumber,
    IReadOnlyDictionary<string, string> Details)
{
    public static CollectionImportIssueResponse From(CollectionImportIssue issue) => new(
        issue.Severity == CollectionImportIssueSeverity.Error
            ? CollectionImportIssueSeverityToken.Error
            : CollectionImportIssueSeverityToken.Warning,
        issue.Code,
        issue.Message,
        issue.LineNumber,
        new SortedDictionary<string, string>(issue.Details.ToDictionary(), StringComparer.Ordinal));
}

/// <summary>
/// The applied envelope: the format and one section per format, of which exactly the one
/// <see cref="Format"/> names holds that format's applied counts.
/// </summary>
internal sealed record CollectionImportApplyResponse(
    string Format,
    CollectionManaBoxCsvAppliedResponse? ManaBoxCsv,
    CollectionBackupAppliedResponse? GrimoireBackup)
{
    public static CollectionImportApplyResponse From(string format, CollectionImportApplied applied) => applied switch
    {
        ManaBoxCsvImportApplied csv => new(
            format,
            new CollectionManaBoxCsvAppliedResponse(csv.CopiesAdded, csv.GroupsTouched, csv.RowsSkipped),
            null),
        GrimoireBackupImportApplied backup => new(format, null, CollectionBackupAppliedResponse.From(backup)),
        _ => throw new InvalidOperationException("Unknown collection import result.")
    };
}

/// <summary>A committed ManaBox CSV import: the copies added, the groups they joined or formed, and the rows skipped.</summary>
internal sealed record CollectionManaBoxCsvAppliedResponse(int CopiesAdded, int GroupsTouched, int RowsSkipped);

/// <summary>
/// Documents the incomplete-import <c>422</c> body in the application document: the rebuilt
/// preview envelope as <c>preview</c>. The runtime body is written by the shared Problem Details
/// service with the same members.
/// </summary>
internal sealed record CollectionImportIncompleteProblem(
    string Type,
    string Title,
    int Status,
    string Instance,
    string TraceId,
    CollectionImportPreviewResponse Preview);

[JsonConverter(typeof(JsonStringEnumConverter<CollectionImportRowStatusToken>))]
internal enum CollectionImportRowStatusToken
{
    [JsonStringEnumMemberName("importable")]
    Importable,

    [JsonStringEnumMemberName("skipped")]
    Skipped
}

[JsonConverter(typeof(JsonStringEnumConverter<CollectionImportIssueSeverityToken>))]
internal enum CollectionImportIssueSeverityToken
{
    [JsonStringEnumMemberName("error")]
    Error,

    [JsonStringEnumMemberName("warning")]
    Warning
}
