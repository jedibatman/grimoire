using System.Collections.Immutable;
using Grimoire.Server.Features.Catalog.Contracts;

namespace Grimoire.Server.Features.Collection.Internal.Import;

/// <summary>An import issue's severity. A file-level error blocks the import; a row error skips the row.</summary>
internal enum CollectionImportIssueSeverity
{
    Error,
    Warning
}

/// <summary>
/// A file-level or row issue: its snake_case <paramref name="Code"/>, a user-facing message,
/// the 1-based line of the record it belongs to (null for a file-level issue), and details
/// keyed by snake_case name in ordinal order.
/// </summary>
internal sealed record CollectionImportIssue(
    CollectionImportIssueSeverity Severity,
    string Code,
    string Message,
    int? LineNumber,
    IReadOnlyDictionary<string, string> Details);

/// <summary>Whether a data record will be imported or was skipped for a row error.</summary>
internal enum CollectionImportRowStatus
{
    Importable,
    Skipped
}

/// <summary>
/// One data record after mapping and resolution. The source fields are the record's own
/// <c>Name</c>, <c>Set code</c>, and <c>Collector number</c> as written, so a skipped row can
/// still be recognized. <paramref name="Print"/> is the resolved print, null when the row did
/// not resolve. Finish, condition, and copies are null when the row's own value did not map.
/// </summary>
internal sealed record CollectionImportRow(
    int LineNumber,
    CollectionImportRowStatus Status,
    string SourceName,
    string SourceSetCode,
    string SourceCollectorNumber,
    CatalogPrintReference? Print,
    string? Finish,
    string? Condition,
    int? Copies);

/// <summary>
/// The preview totals. Import groups count the distinct (print, finish, condition) triples of
/// the importable rows.
/// </summary>
internal sealed record CollectionImportTotals(
    int RowsRead,
    int ImportableRows,
    int SkippedRows,
    int CopiesToAdd,
    int ImportGroups);

/// <summary>
/// A complete or incomplete import preview. <paramref name="SourceText"/> is the
/// newline-normalized text, null when the upload is not valid UTF-8; <paramref name="SourceHash"/>
/// is the lowercase SHA-256 hex of the newline-normalized bytes.
/// </summary>
internal sealed record CollectionImportPreview(
    string? SourceText,
    string SourceHash,
    IReadOnlyList<CollectionImportRow> Rows,
    IReadOnlyList<CollectionImportIssue> Issues,
    CollectionImportTotals Totals,
    bool Complete,
    string Fingerprint);

/// <summary>The import's issue codes and messages.</summary>
internal static class CollectionImportIssues
{
    public const string FileTooLarge = "file_too_large";
    public const string InvalidEncoding = "invalid_encoding";
    public const string MalformedCsv = "malformed_csv";
    public const string UnsupportedCsvHeader = "unsupported_csv_header";
    public const string TooManyRows = "too_many_rows";
    public const string EmptyImport = "empty_import";
    public const string CatalogNotSynced = "catalog_not_synced";
    public const string ImportTooLarge = "import_too_large";
    public const string NoImportableRows = "no_importable_rows";

    public const string MalformedRow = "malformed_row";
    public const string InvalidQuantity = "invalid_quantity";
    public const string InvalidFinish = "invalid_finish";
    public const string InvalidCondition = "invalid_condition";
    public const string PrintNotFound = "print_not_found";
    public const string AmbiguousPrint = "ambiguous_print";
    public const string PrintNameMismatch = "print_name_mismatch";
    public const string FinishUnavailable = "finish_unavailable";

    public const string ScryfallIdNotInCatalog = "scryfall_id_not_in_catalog";
    public const string LanguageNotRecorded = "language_not_recorded";
    public const string AttributeNotRecorded = "attribute_not_recorded";

    public static readonly IReadOnlyDictionary<string, string> NoDetails =
        ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal);

    private static readonly Dictionary<string, string> Messages = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [FileTooLarge] = "The file is larger than 2 MiB. Export one binder at a time.",
        [InvalidEncoding] = "The file is not UTF-8 text, or it contains a control character.",
        [MalformedCsv] = "The file is not valid CSV: a quoted field never closes.",
        [UnsupportedCsvHeader] = "The file is not a ManaBox export: its header is missing or repeats a required column.",
        [TooManyRows] = "The file has more than 10,000 rows. Export one binder at a time.",
        [EmptyImport] = "The file has no card rows.",
        [CatalogNotSynced] = "The card catalog has not been synchronized yet, so no row can be matched.",
        [ImportTooLarge] = "The file adds more than 25,000 copies. Export one binder at a time.",
        [NoImportableRows] = "No row can be imported.",
        [MalformedRow] = "The row has a different number of fields than the header.",
        [InvalidQuantity] = "The quantity must be a whole number from 1 to 5000.",
        [InvalidFinish] = "The foil value must be normal, foil, or etched.",
        [InvalidCondition] = "The condition is not one ManaBox writes.",
        [PrintNotFound] = "No catalog printing matches this row.",
        [AmbiguousPrint] = "Several catalog printings share this set code and collector number.",
        [PrintNameMismatch] = "The catalog printing with this set code and collector number is a different card.",
        [FinishUnavailable] = "This printing does not come in this finish.",
        [ScryfallIdNotInCatalog] = "The Scryfall ID is not in the catalog, so the row was matched by set code and collector number.",
        [LanguageNotRecorded] = "The card's language is not recorded; the copy is stored as its catalog printing.",
        [AttributeNotRecorded] = "These attributes are not recorded on the copy."
    };

    public static CollectionImportIssue FileError(string code, IReadOnlyDictionary<string, string>? details = null) =>
        new(CollectionImportIssueSeverity.Error, code, Messages[code], null, details ?? NoDetails);

    public static CollectionImportIssue RowError(string code, int lineNumber) =>
        new(CollectionImportIssueSeverity.Error, code, Messages[code], lineNumber, NoDetails);

    public static CollectionImportIssue RowWarning(string code, int lineNumber, IReadOnlyDictionary<string, string>? details = null) =>
        new(CollectionImportIssueSeverity.Warning, code, Messages[code], lineNumber, details ?? NoDetails);

    public static IReadOnlyDictionary<string, string> Details(params (string Key, string Value)[] entries) =>
        entries.Aggregate(
            ImmutableSortedDictionary.Create<string, string>(StringComparer.Ordinal),
            static (details, entry) => details.Add(entry.Key, entry.Value));
}
