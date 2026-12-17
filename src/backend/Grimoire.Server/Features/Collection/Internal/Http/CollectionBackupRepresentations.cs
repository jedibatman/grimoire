using System.Globalization;
using System.Text.Json.Serialization;
using Grimoire.Server.Features.Collection.Internal.Backup;

namespace Grimoire.Server.Features.Collection.Internal.Http;

// The grimoireBackup sections of the import envelopes (design, Preview Body). Members are
// camelCase like the rest of the browser import wire; issue detail keys are data tokens and
// stay as written.

/// <summary>
/// The <c>grimoireBackup</c> preview section: the document header (null when a file-level
/// issue of order 1 to 4 stopped the read), the seven totals, every issue counted by severity
/// then code, the first 1,000 issues, and the first 2,000 change groups, each list with its
/// truncation flag.
/// </summary>
internal sealed record CollectionBackupPreviewResponse(
    CollectionBackupDocumentResponse? Document,
    CollectionBackupTotalsResponse Totals,
    IReadOnlyList<CollectionBackupIssueCountResponse> IssueCounts,
    IReadOnlyList<CollectionBackupIssueResponse> Issues,
    bool IssuesTruncated,
    IReadOnlyList<CollectionBackupChangeResponse> Changes,
    bool ChangesTruncated)
{
    public static CollectionBackupPreviewResponse From(CollectionBackupPlan plan) => new(
        CollectionBackupDocumentResponse.From(plan.Header, plan.Account),
        CollectionBackupTotalsResponse.From(plan.Totals),
        [.. plan.IssueCounts.Select(static count => new CollectionBackupIssueCountResponse(Severity(count.Severity), count.Code, count.Count))],
        [.. plan.ListedIssues.Select(CollectionBackupIssueResponse.From)],
        plan.IssuesTruncated,
        [.. plan.Changes.Select(CollectionBackupChangeResponse.From)],
        plan.ChangesTruncated);

    internal static CollectionImportIssueSeverityToken Severity(string severity) => severity switch
    {
        CollectionBackupTokens.Error => CollectionImportIssueSeverityToken.Error,
        CollectionBackupTokens.Warning => CollectionImportIssueSeverityToken.Warning,
        _ => throw new InvalidOperationException("Unknown backup issue severity.")
    };
}

/// <summary>
/// The document header as read: <see cref="Version"/> when the file's <c>version</c> is an
/// integer that fits (null for any other number, such as <c>2.0</c> or <c>1e1</c>), and
/// <c>exportedAt</c>, <c>source</c>, and the <c>copies</c> array's length as read, each null
/// when absent or of the wrong type; and the file's account match (Account Marker), null when
/// its <c>version</c> is not 1 or its <c>account</c> is invalid. The marker itself is never
/// answered.
/// </summary>
internal sealed record CollectionBackupDocumentResponse(
    int? Version,
    string? ExportedAt,
    string? Source,
    CollectionBackupAccountToken? Account,
    int? Copies)
{
    public static CollectionBackupDocumentResponse? From(CollectionBackupHeader? header, CollectionBackupAccountMatch? account) =>
        header is null
            ? null
            : new(
                int.TryParse(header.Version, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var version) ? version : null,
                header.ExportedAt,
                header.Source,
                account switch
                {
                    CollectionBackupAccountMatch.Same => CollectionBackupAccountToken.Same,
                    CollectionBackupAccountMatch.None => CollectionBackupAccountToken.None,
                    CollectionBackupAccountMatch.Other => CollectionBackupAccountToken.Other,
                    _ => null
                },
                header.Copies);
}

/// <summary>The seven preview totals.</summary>
internal sealed record CollectionBackupTotalsResponse(
    int CopiesRead,
    int CopiesToCreate,
    int CopiesToUpdate,
    int CopiesUnchanged,
    int CopiesKeptNewer,
    int CopiesSkipped,
    int CopiesToDelete)
{
    public static CollectionBackupTotalsResponse From(CollectionBackupTotals totals) => new(
        totals.CopiesRead,
        totals.CopiesToCreate,
        totals.CopiesToUpdate,
        totals.CopiesUnchanged,
        totals.CopiesKeptNewer,
        totals.CopiesSkipped,
        totals.CopiesToDelete);
}

/// <summary>How many issues share one severity and code.</summary>
internal sealed record CollectionBackupIssueCountResponse(CollectionImportIssueSeverityToken Severity, string Code, int Count);

/// <summary>
/// One issue. A file-level issue has no <see cref="Index"/>; <see cref="CopyId"/> is the row's
/// id when readable. <see cref="Details"/> keys are data tokens, written as-is.
/// </summary>
internal sealed record CollectionBackupIssueResponse(
    CollectionImportIssueSeverityToken Severity,
    string Code,
    int? Index,
    Guid? CopyId,
    string Message,
    IReadOnlyDictionary<string, string> Details)
{
    public static CollectionBackupIssueResponse From(CollectionBackupIssue issue) => new(
        CollectionBackupPreviewResponse.Severity(issue.Severity),
        issue.Code,
        issue.Index,
        issue.CopyId,
        issue.Message,
        new SortedDictionary<string, string>(issue.Details.ToDictionary(), StringComparer.Ordinal));
}

/// <summary>
/// Created, updated, or deleted copies sharing an action and the eight grouping fields, with
/// the values written (for <c>delete</c>, the stored values), and how many copies.
/// </summary>
internal sealed record CollectionBackupChangeResponse(
    CollectionBackupChangeActionToken Action,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes,
    int Copies)
{
    public static CollectionBackupChangeResponse From(CollectionBackupChangeGroup group) => new(
        group.Action switch
        {
            CollectionBackupTokens.Create => CollectionBackupChangeActionToken.Create,
            CollectionBackupTokens.Update => CollectionBackupChangeActionToken.Update,
            CollectionBackupTokens.Delete => CollectionBackupChangeActionToken.Delete,
            _ => throw new InvalidOperationException("Unknown backup change action.")
        },
        group.Game,
        group.Name,
        group.SetCode,
        group.CollectorNumber,
        group.CatalogPrintId,
        group.Finish,
        group.Condition,
        group.Notes,
        group.Copies);
}

/// <summary>The <c>grimoireBackup</c> applied section: the six counts.</summary>
internal sealed record CollectionBackupAppliedResponse(
    int CopiesCreated,
    int CopiesUpdated,
    int CopiesDeleted,
    int CopiesUnchanged,
    int CopiesKeptNewer,
    int CopiesSkipped)
{
    public static CollectionBackupAppliedResponse From(GrimoireBackupImportApplied applied) => new(
        applied.CopiesCreated,
        applied.CopiesUpdated,
        applied.CopiesDeleted,
        applied.CopiesUnchanged,
        applied.CopiesKeptNewer,
        applied.CopiesSkipped);
}

/// <summary>The account match tokens of <c>document.account</c>.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CollectionBackupAccountToken>))]
internal enum CollectionBackupAccountToken
{
    [JsonStringEnumMemberName(CollectionBackupTokens.Same)]
    Same,

    [JsonStringEnumMemberName(CollectionBackupTokens.None)]
    None,

    [JsonStringEnumMemberName(CollectionBackupTokens.Other)]
    Other
}

[JsonConverter(typeof(JsonStringEnumConverter<CollectionBackupChangeActionToken>))]
internal enum CollectionBackupChangeActionToken
{
    [JsonStringEnumMemberName("create")]
    Create,

    [JsonStringEnumMemberName("update")]
    Update,

    [JsonStringEnumMemberName("delete")]
    Delete
}
