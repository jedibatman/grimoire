using System.Globalization;

namespace Grimoire.Server.Features.Collection.Internal.Backup;

/// <summary>
/// Grimoire collection backup format version 1: its members, tokens, limits, issue codes and
/// messages, the Timestamp text, and the id order. The <c>collection-portability</c> spec is
/// normative; the shared fixtures in <c>src/contracts/collection-backup/v1/</c> pin these
/// values, and <c>schema.json</c> there must list the same members, enumerations, and limits.
/// </summary>
internal static class CollectionBackupFormat
{
    /// <summary>The <c>format</c> member's only value.</summary>
    public const string FormatName = "grimoire-collection-backup";

    /// <summary>The <c>version</c> this reader and writer implement.</summary>
    public const int Version = 1;

    /// <summary>The <c>source</c> the web writer writes.</summary>
    public const string WebSource = "web";

    /// <summary>The <c>source</c> the iPhone app's writer writes.</summary>
    public const string IosSource = "ios";

    /// <summary>The longest <c>source</c> a reader accepts.</summary>
    public const int MaxSourceLength = 32;

    /// <summary>The file extension the writers use; importers also accept <c>json</c>.</summary>
    public const string FileExtension = "grimoirebackup";

    public const string MediaType = "application/vnd.grimoire.collection-backup+json";

    /// <summary>The exported type identifier a client declares for backup files.</summary>
    public const string TypeIdentifier = "app.grimoire.collection-backup";

    /// <summary>The largest file an import reads (64 MiB); larger is <c>file_too_large</c>.</summary>
    public const long MaxFileBytes = 67_108_864;

    /// <summary>The most copies a file may hold; more is <c>too_many_copies</c>.</summary>
    public const int MaxCopies = 100_000;

    /// <summary>The longest text member, in code points after normalization.</summary>
    public const int MaxTextCodePoints = 255;

    /// <summary>The deepest nesting of arrays and objects, the top-level object being depth 1.</summary>
    public const int MaxDepth = 64;

    /// <summary>The preview and apply request body limit (64 MiB plus 64 KiB); larger is <c>413</c>.</summary>
    public const long MaxRequestBodyBytes = 67_174_400;

    /// <summary>The issues a preview lists; <c>issueCounts</c> counts them all.</summary>
    public const int MaxListedIssues = 1_000;

    /// <summary>The change groups a preview lists.</summary>
    public const int MaxListedChanges = 2_000;

    /// <summary>How far past the server's clock an <c>updated_at</c> may be before <c>future_timestamp</c>.</summary>
    public static readonly TimeSpan FutureTimestampTolerance = TimeSpan.FromHours(24);

    /// <summary>The member names, top level then Copy.</summary>
    public static class Members
    {
        public const string Format = "format";
        public const string Version = "version";
        public const string ExportedAt = "exported_at";
        public const string Source = "source";
        public const string Account = "account";
        public const string Copies = "copies";

        public const string Id = "id";
        public const string Game = "game";
        public const string Name = "name";
        public const string SetCode = "set_code";
        public const string CollectorNumber = "collector_number";
        public const string CatalogPrintId = "catalog_print_id";
        public const string Finish = "finish";
        public const string Condition = "condition";
        public const string Notes = "notes";
        public const string InsertedAt = "inserted_at";
        public const string UpdatedAt = "updated_at";
    }

    /// <summary>The top-level members in writer order.</summary>
    public static readonly IReadOnlyList<string> DocumentMembers =
        [Members.Format, Members.Version, Members.ExportedAt, Members.Source, Members.Account, Members.Copies];

    /// <summary>The top-level members a reader requires: all but <c>account</c>, whose absence means null.</summary>
    public static readonly IReadOnlyList<string> RequiredDocumentMembers =
        [Members.Format, Members.Version, Members.ExportedAt, Members.Source, Members.Copies];

    /// <summary>The Copy members in writer order.</summary>
    public static readonly IReadOnlyList<string> CopyMembers =
    [
        Members.Id, Members.Game, Members.Name, Members.SetCode, Members.CollectorNumber, Members.CatalogPrintId,
        Members.Finish, Members.Condition, Members.Notes, Members.InsertedAt, Members.UpdatedAt
    ];

    /// <summary>The Copy members a reader requires; the others may be absent, meaning null.</summary>
    public static readonly IReadOnlyList<string> RequiredCopyMembers =
    [
        Members.Id, Members.Game, Members.Name, Members.Finish, Members.Condition, Members.InsertedAt, Members.UpdatedAt
    ];

    /// <summary>The text members bounded at <see cref="MaxTextCodePoints"/>.</summary>
    public static readonly IReadOnlyList<string> TextMembers =
        [Members.Name, Members.SetCode, Members.CollectorNumber, Members.Notes];

    /// <summary>The <c>game</c> tokens, compared exactly.</summary>
    public static readonly IReadOnlyList<string> Games = ["mtg", "pokemon", "lorcana", "yugioh", "other"];

    /// <summary>The <c>finish</c> tokens, compared exactly; <c>unknown</c> is the stored-only value.</summary>
    public static readonly IReadOnlyList<string> Finishes = ["nonfoil", "foil", "etched", "unknown"];

    /// <summary>The <c>condition</c> tokens, compared exactly.</summary>
    public static readonly IReadOnlyList<string> Conditions =
        ["mint", "near_mint", "light_played", "moderately_played", "heavily_played", "damaged"];

    /// <summary>The only game whose copies may name a catalog print.</summary>
    public const string PrintGame = "mtg";

    /// <summary>The finish that never warns <c>finish_not_offered</c>.</summary>
    public const string UnknownFinish = "unknown";

    /// <summary>The import modes.</summary>
    public const string MergeMode = "merge";

    public const string ReplaceMode = "replace";

    public static readonly IReadOnlyList<string> Modes = [MergeMode, ReplaceMode];

    /// <summary>The issue codes, file-level, row error, and warning.</summary>
    public static class Codes
    {
        public const string FileTooLarge = "file_too_large";
        public const string InvalidEncoding = "invalid_encoding";
        public const string MalformedJson = "malformed_json";
        public const string UnsupportedFormat = "unsupported_format";
        public const string NewerVersion = "newer_version";
        public const string UnsupportedVersion = "unsupported_version";
        public const string InvalidDocument = "invalid_document";
        public const string TooManyCopies = "too_many_copies";
        public const string DuplicateCopyId = "duplicate_copy_id";
        public const string CatalogNotSynced = "catalog_not_synced";
        public const string NoImportableCopies = "no_importable_copies";
        public const string RowErrorsBlockReplace = "row_errors_block_replace";

        public const string InvalidCopy = "invalid_copy";
        public const string InvalidId = "invalid_id";
        public const string InvalidGame = "invalid_game";
        public const string InvalidName = "invalid_name";
        public const string InvalidSetCode = "invalid_set_code";
        public const string InvalidCollectorNumber = "invalid_collector_number";
        public const string InvalidPrintId = "invalid_print_id";
        public const string PrintGameMismatch = "print_game_mismatch";
        public const string InvalidFinish = "invalid_finish";
        public const string InvalidCondition = "invalid_condition";
        public const string InvalidNotes = "invalid_notes";
        public const string InvalidTimestamp = "invalid_timestamp";

        public const string PrintNotInCatalog = "print_not_in_catalog";
        public const string IdentityFromCatalog = "identity_from_catalog";
        public const string FinishNotOffered = "finish_not_offered";
        public const string FutureTimestamp = "future_timestamp";
        public const string SameTimeDiffers = "same_time_differs";
        public const string PrintLinkRemoved = "print_link_removed";
    }

    /// <summary>
    /// The <c>identity_from_catalog</c> details key: the differing members in the order
    /// <c>name</c>, <c>set_code</c>, <c>collector_number</c>, joined by <c>,</c>.
    /// </summary>
    public const string FieldsDetail = "fields";

    /// <summary>The file-level codes in check order; the first found is the only one reported.</summary>
    public static readonly IReadOnlyList<string> FileIssueCodes =
    [
        Codes.FileTooLarge, Codes.InvalidEncoding, Codes.MalformedJson, Codes.UnsupportedFormat, Codes.NewerVersion,
        Codes.UnsupportedVersion, Codes.InvalidDocument, Codes.TooManyCopies, Codes.DuplicateCopyId,
        Codes.CatalogNotSynced, Codes.NoImportableCopies, Codes.RowErrorsBlockReplace
    ];

    /// <summary>The row errors in check order; the first found is the row's only error.</summary>
    public static readonly IReadOnlyList<string> RowErrorCodes =
    [
        Codes.InvalidCopy, Codes.InvalidId, Codes.InvalidGame, Codes.InvalidName, Codes.InvalidSetCode,
        Codes.InvalidCollectorNumber, Codes.InvalidPrintId, Codes.PrintGameMismatch, Codes.InvalidFinish,
        Codes.InvalidCondition, Codes.InvalidNotes, Codes.InvalidTimestamp
    ];

    /// <summary>The row warnings in the order a row carries them.</summary>
    public static readonly IReadOnlyList<string> WarningCodes =
    [
        Codes.PrintNotInCatalog, Codes.IdentityFromCatalog, Codes.FinishNotOffered, Codes.FutureTimestamp,
        Codes.SameTimeDiffers, Codes.PrintLinkRemoved
    ];

    private static readonly Dictionary<string, string> Messages = new(StringComparer.Ordinal)
    {
        [Codes.FileTooLarge] = "The file is larger than 64 MiB.",
        [Codes.InvalidEncoding] = "The file is not UTF-8 text.",
        [Codes.MalformedJson] = "The file is not valid JSON.",
        [Codes.UnsupportedFormat] = "The file is not a Grimoire backup.",
        [Codes.NewerVersion] = "This backup was made by a newer version of Grimoire. Update Grimoire, then try again.",
        [Codes.UnsupportedVersion] = "This backup's version is not supported.",
        [Codes.InvalidDocument] = "The backup is damaged: its header is incomplete or invalid.",
        [Codes.TooManyCopies] = "The backup has more than 100,000 copies.",
        [Codes.DuplicateCopyId] = "The backup is damaged: two copies share one id.",
        [Codes.CatalogNotSynced] = "The card catalog is not ready yet. Try again after the catalog import finishes.",
        [Codes.NoImportableCopies] = "Nothing in this backup can be imported.",
        [Codes.RowErrorsBlockReplace] =
            "Replace needs every copy in the backup to be valid. Fix or remove the copies with errors, or use Merge.",

        [Codes.InvalidCopy] = "This copy is not a JSON object.",
        [Codes.InvalidId] = "This copy's id is missing or is not a valid id.",
        [Codes.InvalidGame] = "This copy's game is missing or not supported.",
        [Codes.InvalidName] =
            "This copy's name is missing, longer than 255 characters, or holds a character that isn't allowed.",
        [Codes.InvalidSetCode] = "This copy's set code is longer than 255 characters or isn't text.",
        [Codes.InvalidCollectorNumber] = "This copy's collector number is longer than 255 characters or isn't text.",
        [Codes.InvalidPrintId] = "This copy's catalog print id is not a valid id.",
        [Codes.PrintGameMismatch] = "Only Magic copies can name a catalog print.",
        [Codes.InvalidFinish] = "This copy's finish is missing or not supported.",
        [Codes.InvalidCondition] = "This copy's condition is missing or not supported.",
        [Codes.InvalidNotes] = "This copy's notes are longer than 255 characters or aren't text.",
        [Codes.InvalidTimestamp] = "This copy's dates are missing, not valid, or out of order.",

        [Codes.PrintNotInCatalog] =
            "This print isn't in the card catalog. The copy is restored without a print and has no price.",
        [Codes.IdentityFromCatalog] = "The card details differ from the catalog. The catalog's details are used.",
        [Codes.FinishNotOffered] = "The catalog doesn't list this finish for this print. The copy keeps it.",
        [Codes.FutureTimestamp] =
            "This copy was changed more than a day in the future. Check the clock of the device that made the backup.",
        [Codes.SameTimeDiffers] = "This copy changed at the same time here and in the backup. The copy here is kept.",
        [Codes.PrintLinkRemoved] = "Saving removes this copy's link to its catalog print."
    };

    /// <summary>The message of a file-level, row error, or warning code, with no placeholders.</summary>
    public static string MessageFor(string code) =>
        Messages.TryGetValue(code, out var message)
            ? message
            : throw new ArgumentOutOfRangeException(nameof(code), code, "Not a backup issue code.");

    /// <summary>Whether <paramref name="source"/> is 1 to 32 characters of <c>a</c>-<c>z</c>, <c>0</c>-<c>9</c>, and <c>-</c>.</summary>
    public static bool IsSource(string source)
    {
        if (source.Length is 0 or > MaxSourceLength)
        {
            return false;
        }

        foreach (var character in source)
        {
            if (character is not ((>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Reads a Timestamp: exactly <c>YYYY-MM-DDTHH:MM:SSZ</c> in ASCII digits, year
    /// <c>0001</c> to <c>9999</c>, a day that exists in that month of the proleptic Gregorian
    /// calendar, hour <c>00</c> to <c>23</c>, minute and second <c>00</c> to <c>59</c>. The
    /// value is UTC.
    /// </summary>
    public static bool TryParseTimestamp(string? text, out DateTime value)
    {
        value = default;
        if (text is not { Length: 20 } ||
            text[4] != '-' || text[7] != '-' || text[10] != 'T' || text[13] != ':' || text[16] != ':' || text[19] != 'Z' ||
            !TryDigits(text, 0, 4, out var year) || !TryDigits(text, 5, 2, out var month) ||
            !TryDigits(text, 8, 2, out var day) || !TryDigits(text, 11, 2, out var hour) ||
            !TryDigits(text, 14, 2, out var minute) || !TryDigits(text, 17, 2, out var second))
        {
            return false;
        }

        if (year < 1 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
            hour > 23 || minute > 59 || second > 59)
        {
            return false;
        }

        value = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);
        return true;
    }

    /// <summary>
    /// Writes a Timestamp. The instant must be whole seconds and not local time; an
    /// unspecified kind is read as UTC, as <c>timestamp(0)</c> columns are stored.
    /// </summary>
    public static string FormatTimestamp(DateTime value)
    {
        if (value.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException("A backup Timestamp is UTC, never local time.", nameof(value));
        }

        if (value.Ticks % TimeSpan.TicksPerSecond != 0)
        {
            throw new ArgumentException("A backup Timestamp has whole seconds.", nameof(value));
        }

        return value.ToString("yyyy'-'MM'-'dd'T'HH':'mm':'ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The writers' file name: <c>grimoire-YYYY-MM-DD.grimoirebackup</c>, the export date in
    /// UTC. A local time is refused, as <see cref="FormatTimestamp"/> refuses it.
    /// </summary>
    public static string FileName(DateTime exportedAt)
    {
        if (exportedAt.Kind == DateTimeKind.Local)
        {
            throw new ArgumentException("A backup file name uses the UTC date, never local time.", nameof(exportedAt));
        }

        return $"grimoire-{exportedAt.ToString("yyyy'-'MM'-'dd", CultureInfo.InvariantCulture)}.{FileExtension}";
    }

    /// <summary>An id as the format writes it: lowercase hyphenated.</summary>
    public static string IdText(Guid id) => id.ToString("D", CultureInfo.InvariantCulture);

    /// <summary>
    /// The format's id order: ordinal order of the lowercase hyphenated text, which equals
    /// PostgreSQL's <c>uuid</c> order. Never the order of <see cref="Guid.ToByteArray()"/>,
    /// whose first three fields are little-endian.
    /// </summary>
    public static int CompareIds(Guid left, Guid right) => string.CompareOrdinal(IdText(left), IdText(right));

    /// <summary><see cref="CompareIds"/> as a comparer.</summary>
    public static readonly IComparer<Guid> IdOrder = Comparer<Guid>.Create(CompareIds);

    private static bool TryDigits(string text, int start, int length, out int value)
    {
        value = 0;
        for (var index = start; index < start + length; index++)
        {
            var character = text[index];
            if (character is < '0' or > '9')
            {
                return false;
            }

            value = (value * 10) + (character - '0');
        }

        return true;
    }
}
