using System.Collections.Immutable;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// One copy's eleven members: a row as read and normalized, an owner's stored copy, or the
/// values a row would write. Timestamps are UTC whole seconds.
/// </summary>
internal sealed record CollectionBackupCopy(
    Guid Id,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes,
    DateTime InsertedAt,
    DateTime UpdatedAt);

/// <summary>The import modes.</summary>
internal enum CollectionBackupMode
{
    /// <summary>Create and update by copy id, last writer wins on <c>updated_at</c>, never delete.</summary>
    Merge,

    /// <summary>Make the owner's collection equal the file.</summary>
    Replace
}

/// <summary>The row and change-group action tokens, and the mode and severity tokens.</summary>
internal static class CollectionBackupTokens
{
    public const string Create = "create";
    public const string Update = "update";
    public const string Unchanged = "unchanged";
    public const string KeptNewer = "kept_newer";
    public const string Skipped = "skipped";
    public const string Delete = "delete";

    public const string Error = "error";
    public const string Warning = "warning";

    /// <summary>The details key of <c>print_link_removed</c>: the stored print id.</summary>
    public const string StoredPrintIdDetail = "storedPrintId";

    /// <summary>The details key of <c>duplicate_copy_id</c>: the first such copy id.</summary>
    public const string CopyIdDetail = "copyId";

    /// <summary>The account match tokens (<see cref="CollectionBackupAccountMatch"/>).</summary>
    public const string Same = "same";
    public const string None = "none";
    public const string Other = "other";

    /// <summary>The <c>ids</c> tokens of events <c>1752</c> and <c>1753</c>: the file's ids are written, or new ones.</summary>
    public const string FileIdsWritten = "file";
    public const string NewIdsWritten = "new";

    public static string NoAccountIds(CollectionBackupNoAccountIds choice) => choice switch
    {
        CollectionBackupNoAccountIds.Use => Portability.CollectionImportPlanInput.UseIds,
        CollectionBackupNoAccountIds.New => Portability.CollectionImportPlanInput.NewIds,
        _ => throw new ArgumentOutOfRangeException(nameof(choice), choice, null)
    };

    public static string Account(CollectionBackupAccountMatch match) => match switch
    {
        CollectionBackupAccountMatch.Same => Same,
        CollectionBackupAccountMatch.None => None,
        CollectionBackupAccountMatch.Other => Other,
        _ => throw new ArgumentOutOfRangeException(nameof(match), match, null)
    };

    public static string Mode(CollectionBackupMode mode) => mode switch
    {
        CollectionBackupMode.Merge => CollectionBackupFormat.MergeMode,
        CollectionBackupMode.Replace => CollectionBackupFormat.ReplaceMode,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };
}

/// <summary>
/// A file-level issue (no <see cref="Index"/>) or a row issue: severity token, code, the
/// design's message, the row's zero-based index and readable copy id, and details keyed in
/// ordinal order.
/// </summary>
internal sealed record CollectionBackupIssue(
    string Severity,
    string Code,
    string Message,
    int? Index,
    Guid? CopyId,
    IReadOnlyDictionary<string, string> Details)
{
    public static readonly IReadOnlyDictionary<string, string> NoDetails =
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    public static CollectionBackupIssue FileError(string code, IReadOnlyDictionary<string, string>? details = null) =>
        new(CollectionBackupTokens.Error, code, CollectionBackupFormat.MessageFor(code), null, null, details ?? NoDetails);

    public static CollectionBackupIssue RowError(string code, int index, Guid? copyId) =>
        new(CollectionBackupTokens.Error, code, CollectionBackupFormat.MessageFor(code), index, copyId, NoDetails);

    public static CollectionBackupIssue RowWarning(
        string code,
        int index,
        Guid copyId,
        IReadOnlyDictionary<string, string>? details = null) =>
        new(CollectionBackupTokens.Warning, code, CollectionBackupFormat.MessageFor(code), index, copyId, details ?? NoDetails);

    public static IReadOnlyDictionary<string, string> Detail(string key, string value) =>
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal).Add(key, value);
}

/// <summary>
/// The top-level members as read, for the preview's <c>document</c>: the <c>version</c>
/// number token's text (null when not a number), <c>exported_at</c> and <c>source</c> (null
/// when not strings), and the length of <c>copies</c> (null when not an array).
/// <see cref="Account"/> is the account marker, null when <c>account</c> is absent, null, or
/// invalid; <see cref="AccountInvalid"/> says it was present and not a marker
/// (<c>invalid_document</c>).
/// </summary>
internal sealed record CollectionBackupHeader(
    string? Version,
    string? ExportedAt,
    string? Source,
    int? Copies,
    Guid? Account = null,
    bool AccountInvalid = false);

/// <summary>
/// One element of <c>copies</c>: its zero-based index, its id when readable (a valid id),
/// and either its first row error or its normalized copy.
/// </summary>
internal sealed record CollectionBackupRow(int Index, Guid? CopyId, string? Error, CollectionBackupCopy? Copy);

/// <summary>
/// A read file. <see cref="FileIssue"/> is the first of file-level checks 1 to 9 the reader
/// found (the case-insensitive half of 9), and then <see cref="Rows"/> is empty;
/// <see cref="Header"/> is null when check 1 to 4 stopped the read.
/// </summary>
internal sealed record CollectionBackupDocument(
    CollectionBackupIssue? FileIssue,
    CollectionBackupHeader? Header,
    IReadOnlyList<CollectionBackupRow> Rows)
{
    /// <summary>The length of <c>copies</c> when readable, else zero.</summary>
    public int CopiesRead => Header?.Copies ?? 0;
}

/// <summary>
/// One row's planned outcome: its action token, the restored copy id (the row's id; null when
/// skipped, or when the row is written under a fresh id), the values it would write (null when
/// skipped), and the owner's copy it matched (null for <c>create</c> and <c>skipped</c>).
/// </summary>
internal sealed record CollectionBackupPlannedRow(
    int Index,
    Guid? CopyId,
    string Action,
    Guid? RestoredCopyId,
    CollectionBackupCopy? Written,
    CollectionBackupCopy? Stored);

/// <summary>The seven preview totals.</summary>
internal sealed record CollectionBackupTotals(
    int CopiesRead,
    int CopiesToCreate,
    int CopiesToUpdate,
    int CopiesUnchanged,
    int CopiesKeptNewer,
    int CopiesSkipped,
    int CopiesToDelete);

/// <summary>How many issues share one severity and code.</summary>
internal sealed record CollectionBackupIssueCount(string Severity, string Code, int Count);

/// <summary>
/// Created, updated, or deleted copies sharing an action and the eight grouping fields,
/// with the values written (for <c>delete</c>, the stored values).
/// </summary>
internal sealed record CollectionBackupChangeGroup(
    string Action,
    string Game,
    string Name,
    string? SetCode,
    string? CollectorNumber,
    Guid? CatalogPrintId,
    string Finish,
    string Condition,
    string? Notes,
    int Copies);

/// <summary>
/// A preview's decisions. <see cref="Issues"/> holds every issue (the file-level one first),
/// <see cref="ListedIssues"/> the first 1,000, and <see cref="IssueCounts"/> counts them all
/// by severity (<c>error</c> first) then code. <see cref="Changes"/> lists the first 2,000
/// change groups. <see cref="Deletions"/> are the owner's copies a complete replace deletes,
/// in id order. <see cref="Account"/> is the file's account match, null when the header was
/// not read, its <c>version</c> is not 1, or its <c>account</c> is invalid; the request's
/// <see cref="NoAccountIds"/> never changes it.
/// </summary>
internal sealed record CollectionBackupPlan(
    CollectionBackupMode Mode,
    CollectionBackupAccountMatch? Account,
    CollectionBackupNoAccountIds NoAccountIds,
    bool Complete,
    CollectionBackupHeader? Header,
    CollectionBackupTotals Totals,
    IReadOnlyList<CollectionBackupPlannedRow> Rows,
    IReadOnlyList<CollectionBackupIssue> Issues,
    IReadOnlyList<CollectionBackupIssueCount> IssueCounts,
    IReadOnlyList<CollectionBackupIssue> ListedIssues,
    bool IssuesTruncated,
    IReadOnlyList<CollectionBackupChangeGroup> Changes,
    bool ChangesTruncated,
    IReadOnlyList<CollectionBackupCopy> Deletions)
{
    /// <summary>
    /// Whether the file's ids are neither looked up nor written: another account's file, or a
    /// file naming no account imported with <c>noAccountIds</c> <c>new</c>.
    /// </summary>
    public bool FreshIds => IdsAreFresh(Account, NoAccountIds);

    /// <summary>Whether a file of <paramref name="account"/>, imported with <paramref name="noAccountIds"/>, is written under fresh ids.</summary>
    public static bool IdsAreFresh(CollectionBackupAccountMatch? account, CollectionBackupNoAccountIds noAccountIds) =>
        account == CollectionBackupAccountMatch.Other ||
        (account == CollectionBackupAccountMatch.None && noAccountIds == CollectionBackupNoAccountIds.New);

    /// <summary>The file-level issue, when any.</summary>
    public CollectionBackupIssue? FileIssue => Issues is [{ Index: null } first, ..] ? first : null;
}
